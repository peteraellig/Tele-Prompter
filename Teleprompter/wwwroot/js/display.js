(() => {
  const socket = io();
  const stage = document.getElementById("stage");
  const scroller = document.getElementById("scroller");
  const textContent = document.getElementById("textContent");
  const blankOverlay = document.getElementById("blankOverlay");

  // The embedded controller preview (this same page, loaded in an iframe)
  // is what the operator actually reads from to follow along and judge
  // scroll speed — mirroring it the same way the real display (the
  // teleprompter glass) is mirrored would make it backwards and useless
  // for that. Rotation still applies in the preview (it's genuinely about
  // the physical screen's orientation/aspect, not left-right readability),
  // only the mirror flip is suppressed.
  const isPreview = new URLSearchParams(location.search).has("preview");

  const state = {
    text: "",
    playing: false,
    speed: 150,     // px/s
    fontSize: 80,
    mirror: false,
    rotate: 0,
    startMode: "black",     // "black" | "ready" — set from the controller, not here
    showCuePill: true,      // whether "***label***" renders as a visible pill or an invisible jump anchor
    textColor: "#ffffff",
    textWidthPct: 80,       // text column width, as a % of the stage's own width
    textAlign: "center",    // "left" | "center" | "justify" | "right"
    blanked: false,         // cuts to full black without touching scroll/playback
  };

  // Where the reading line sits, as a fraction of the stage's own height
  // from its top. In "ready start" mode the text's first line rests
  // exactly here; the fixed arrow on the left edge marks the same height.
  const READING_LINE_FRACTION = 1 / 3;

  function viewportSize() {
    if (window.visualViewport) {
      return { w: Math.round(window.visualViewport.width), h: Math.round(window.visualViewport.height) };
    }
    return { w: window.innerWidth, h: window.innerHeight };
  }

  // The stage is the rotating element. At 0/180 it's exactly the viewport;
  // at 90/270 its width/height are swapped, because rotating a WxH box 90
  // degrees around its own center produces a HxW footprint — sizing it
  // that way up front means that footprint exactly re-covers the viewport
  // again, so nothing (text, the reading-line arrow) can swing outside it.
  // The preview never rotates at all (see applyStageTransform), so it also
  // never swaps dimensions — it always just fills its own (landscape) iframe
  // box normally, same as at rotate 0.
  function stageDims() {
    const v = viewportSize();
    const sideways = !isPreview && (state.rotate === 90 || state.rotate === 270);
    return {
      w: sideways ? v.h : v.w,
      h: sideways ? v.w : v.h,
    };
  }

  // Scroller's un-transformed top sits at 100% of the stage's height (see
  // CSS), i.e. one full stage-height below the fold. "Black start" leaves
  // it there (translateY 0 = fully off-screen). "Ready start" pulls it up
  // until its top edge lands exactly on the reading line.
  function restingPosition() {
    if (state.startMode === "ready") {
      return -(stageDims().h * (1 - READING_LINE_FRACTION));
    }
    return 0;
  }

  let position = restingPosition();
  let atRest = true;   // false once playback starts or the user scrolls manually
  let lastTs = null;

  function clamp(v, min, max) { return Math.min(max, Math.max(min, v)); }

  function applyStageTransform() {
    const flip = (state.mirror && !isPreview) ? -1 : 1;
    const rotateDeg = isPreview ? 0 : state.rotate;
    stage.style.transform = `scaleX(${flip}) rotate(${rotateDeg}deg)`;
    applyStageSize();
  }

  // Sizes the stage itself (see stageDims() above) and, from that, the text
  // column width (state.textWidthPct — operator-adjustable, 100/90/80% of
  // the stage's own width; no hard pixel cap, since a fixed ceiling looked
  // fine on a typical 1920px screen but left huge unused black margins on
  // a wide or high-res monitor) and how far below the stage the scroller
  // has to travel to be fully off-screen at rest (padding-bottom
  // percentages in CSS always resolve against the container's *width*,
  // even for a bottom edge, so this has to be a JS pixel value rather than
  // a CSS percentage).
  // 100% no longer means edge-to-edge: the text column now tops out at 90%
  // of the stage's own width even at the "100%" setting, so there's always
  // a visible black margin. The 100/95/90/85/80 options the operator picks
  // from are fractions of that 90% ceiling, not of the raw stage width.
  const MAX_WIDTH_FRACTION = 0.9;

  function applyStageSize() {
    const dims = stageDims();
    stage.style.width = dims.w + "px";
    stage.style.height = dims.h + "px";
    const widthFrac = (clamp(state.textWidthPct, 10, 100) / 100) * MAX_WIDTH_FRACTION;
    scroller.style.width = (dims.w * widthFrac) + "px";
    textContent.style.paddingBottom = dims.h + "px";
  }

  function applyTextStyle() {
    textContent.style.fontSize = state.fontSize + "px";
    textContent.style.color = state.textColor;
    textContent.style.textAlign = state.textAlign;
  }

  // Cue markers: "***label***" (optionally "***order|name***") anywhere in
  // the text — typeable directly in the textarea, or in Word before import.
  // Normally rendered right in the text flow as a visible pill (state
  // .showCuePill); with that off, it collapses to an invisible, zero-size
  // anchor instead — either way it's what jump_cue below scrolls to.
  const CUE_REGEX = /\*\*\*(.+?)\*\*\*/g;

  function renderText(text) {
    textContent.innerHTML = "";
    let lastIndex = 0;
    let match;
    CUE_REGEX.lastIndex = 0;
    while ((match = CUE_REGEX.exec(text)) !== null) {
      if (match.index > lastIndex) {
        textContent.appendChild(document.createTextNode(text.slice(lastIndex, match.index)));
      }
      const raw = match[1];
      const pipeIdx = raw.indexOf("|");
      const name = pipeIdx >= 0 ? raw.slice(pipeIdx + 1) : raw;

      const span = document.createElement("span");
      span.dataset.cue = raw;
      if (state.showCuePill) {
        span.className = "cue-marker";
        span.textContent = "◆ " + name;
      } else {
        span.className = "cue-anchor";
      }
      textContent.appendChild(span);
      lastIndex = CUE_REGEX.lastIndex;
    }
    if (lastIndex < text.length) {
      textContent.appendChild(document.createTextNode(text.slice(lastIndex)));
    }
  }

  // Walks the offsetParent chain to get an element's Y position relative to
  // an ancestor, in *layout* pixels — unaffected by the scroller's own
  // translateY animation (a CSS transform never changes offsetTop), which
  // is exactly what's needed to compute a jump target.
  function layoutOffsetWithin(el, ancestor) {
    let y = 0;
    let node = el;
    while (node && node !== ancestor) {
      y += node.offsetTop;
      node = node.offsetParent;
    }
    return y;
  }

  function applyPosition() {
    scroller.style.transform = `translateY(${position}px)`;
  }

  // The position at which the very last line of text reaches the reading
  // line — the same landmark restingPosition() uses for the *first* line in
  // "ready start" mode, mirrored to the end of the content instead. Once
  // scrolling passes this point there's nothing left to read.
  function contentEndPosition() {
    return -(textContent.scrollHeight - stageDims().h * READING_LINE_FRACTION);
  }

  applyStageTransform();
  applyTextStyle();
  applyPosition();

  // Debug helper for troubleshooting from the browser console; harmless in normal use.
  window.__prompterDebug = { state, get position() { return position; } };

  // The animation loop is entirely local: it is only ever driven by
  // requestAnimationFrame + elapsed time, never by incoming bridge
  // messages. That's what keeps scrolling smooth even if a message is a
  // beat late — it just means a setting updates a beat late, never a stutter.
  function tick(ts) {
    if (lastTs === null) lastTs = ts;
    const dt = (ts - lastTs) / 1000;
    lastTs = ts;
    if (state.playing) {
      position -= state.speed * dt;
      const endPos = contentEndPosition();
      if (position <= endPos) {
        // Reached the natural end of the text: stop locally right away
        // (don't wait for the round trip) and tell the controller, so its
        // Start/Stop button doesn't keep showing "Stop" while nothing is
        // actually moving anymore.
        position = endPos;
        state.playing = false;
        socket.emit("control", { playing: false, scrollEnded: true });
      }
      applyPosition();
    }
    requestAnimationFrame(tick);
  }
  requestAnimationFrame(tick);

  socket.on("state_update", (s) => {
    // Only touch the CSS these specific fields actually affect. Speed in
    // particular changes continuously while dragging the slider; writing
    // width/height/padding (applyStageSize, inside applyStageTransform) on
    // every single one of those messages forces a layout reflow each time,
    // which is what was stuttering the scroll animation — a speed-only
    // update should be a pure JS variable write with zero rendering cost,
    // picked up on the next animation frame like any other tick.
    if (typeof s.playing === "boolean" && s.playing) atRest = false;
    const startModeChanged = typeof s.startMode === "string" && s.startMode !== state.startMode;
    const textOrPillChanged = typeof s.text === "string" || typeof s.showCuePill === "boolean";
    const stageChanged = typeof s.rotate === "number" || typeof s.mirror === "boolean" || typeof s.textWidthPct === "number";
    const textStyleChanged = typeof s.fontSize === "number" || typeof s.textColor === "string" || typeof s.textAlign === "string";

    Object.assign(state, s);

    if (textOrPillChanged) renderText(state.text);
    if (stageChanged) applyStageTransform();
    if (textStyleChanged) applyTextStyle();
    if (startModeChanged && atRest && !state.playing) {
      position = restingPosition();
      applyPosition();
    }
    // Never blanks the embedded controller preview — the operator needs to
    // keep seeing the scrolling text there to know where they are while
    // the real (audience-facing) display is cut to black. The yellow/black
    // warning banner over the preview box already makes the blanked state
    // obvious without also hiding the text underneath it.
    if (typeof s.blanked === "boolean" && !isPreview) blankOverlay.classList.toggle("active", s.blanked);
  });

  socket.on("reset", () => {
    atRest = true;
    position = restingPosition();
    applyPosition();
  });

  socket.on("jump_cue", (data) => {
    const label = data && data.label;
    if (typeof label !== "string") return;
    const target = textContent.querySelector(`[data-cue="${CSS.escape(label)}"]`);
    if (!target) return;
    atRest = false; // a deliberate jump, not the script's resting/start position
    const localY = layoutOffsetWithin(target, scroller);
    position = -(stageDims().h * (1 - READING_LINE_FRACTION)) - localY;
    applyPosition();
  });

  // Manual "page through the text" nudge (controller's ↑/↓ keys, or the
  // fallback keydown handler below on this same window). Two step sizes:
  // "line" scales with the current font size so one press moves roughly
  // one line regardless of how large the text is set; "page" moves nearly
  // a full screen height, with a slight 10% overlap so nothing gets lost
  // between two page-nudges — the same convention as Page Up/Down in a
  // document reader.
  function nudgeStep(unit) {
    return unit === "page" ? stageDims().h * 0.9 : state.fontSize * 1.4;
  }
  socket.on("nudge_scroll", (data) => {
    const dir = data && data.direction === -1 ? -1 : 1;
    atRest = false;
    position -= dir * nudgeStep(data && data.unit);
    applyPosition();
  });

  // Re-anchor to the resting position when the visible area changes, but
  // only while genuinely at rest — never yank the text if the presenter is
  // mid-script. WebView2 is a real Chromium engine, so this is mostly
  // relevant if the display window itself gets resized/moved between
  // monitors of different resolution.
  function handleViewportChange() {
    applyStageSize();
    if (atRest && !state.playing) {
      position = restingPosition();
      applyPosition();
    }
  }
  window.addEventListener("resize", handleViewportChange);

  // ---- Local input: fallback only. In normal use this window sits behind
  // an HDMI converter with no keyboard/mouse of its own — the controller
  // window is what actually gets operated. The preview copy embedded in
  // the controller (an iframe loading this same page) must NOT react to
  // its own mouse/keyboard events, or it'd fight the real controls.
  //
  // No wheel listener here (deliberately, unlike keydown below): the mouse
  // cursor can freely wander onto the second monitor mid-broadcast (e.g.
  // moving between windows), and a stray scroll would silently scrub the
  // script position on live glass. A keypress needs the window actually
  // focused/clicked first, which doesn't happen by accident the same way.
  if (!isPreview) {
    window.addEventListener("keydown", (e) => {
      switch (e.key) {
        case " ":
          e.preventDefault();
          state.playing = !state.playing;
          if (state.playing) atRest = false;
          socket.emit("control", { playing: state.playing });
          break;
        case "ArrowRight":
          if (e.shiftKey) {
            state.fontSize = clamp(state.fontSize + 4, 20, 140);
            applyTextStyle();
            socket.emit("control", { fontSize: state.fontSize });
          } else {
            state.speed = clamp(state.speed + 10, 10, 400);
            socket.emit("control", { speed: state.speed });
          }
          break;
        case "ArrowLeft":
          if (e.shiftKey) {
            state.fontSize = clamp(state.fontSize - 4, 20, 140);
            applyTextStyle();
            socket.emit("control", { fontSize: state.fontSize });
          } else {
            state.speed = clamp(state.speed - 10, 10, 400);
            socket.emit("control", { speed: state.speed });
          }
          break;
        case "ArrowUp":
          atRest = false;
          position += nudgeStep(e.shiftKey ? "page" : "line"); // backward — matches nudge_scroll's convention
          applyPosition();
          break;
        case "ArrowDown":
          atRest = false;
          position -= nudgeStep(e.shiftKey ? "page" : "line"); // forward
          applyPosition();
          break;
        case "m":
        case "M":
          state.mirror = !state.mirror;
          applyStageTransform();
          socket.emit("control", { mirror: state.mirror });
          break;
        case "r":
        case "R":
          state.rotate = (state.rotate + 90) % 360;
          applyStageTransform();
          socket.emit("control", { rotate: state.rotate });
          break;
      }
    });
  }
})();
