(() => {
  const socket = io();

  // Panels move into their own windows (floatReady below), where
  // document.getElementById no longer finds them: remember every element.
  const nodes = {};
  document.querySelectorAll("[id]").forEach((n) => { nodes[n.id] = n; });
  function byId(id) { return nodes[id] || null; }
  // Focus is per window, so ask the document the element is in now.
  function isFocused(n) { return n.ownerDocument.activeElement === n; }

  const el = {
    langToggle: byId("langToggle"),
    resolutionBtn: byId("resolutionBtn"),
    versionTag: byId("versionTag"),
    connDot: byId("connDot"),
    connLabel: byId("connLabel"),
    textHeader: byId("textHeader"),
    cueHint: byId("cueHint"),
    readTimeLabelText: byId("readTimeLabelText"),
    readTimeValue: byId("readTimeValue"),
    showCuePillLabel: byId("showCuePillLabel"),
    resetLabel: byId("resetLabel"),
    speedLabelText: byId("speedLabelText"),
    speedUnitText: byId("speedUnitText"),
    fontSizeLabelText: byId("fontSizeLabelText"),
    fontSizeUnitText: byId("fontSizeUnitText"),
    orientationLabel: byId("orientationLabel"),
    mirrorLabel: byId("mirrorLabel"),
    readyStartWrap: byId("readyStartWrap"),
    readyStartLabel: byId("readyStartLabel"),
    colorLabelText: byId("colorLabelText"),
    widthLabelText: byId("widthLabelText"),
    colorWhiteBtn: byId("colorWhiteBtn"),
    colorYellowBtn: byId("colorYellowBtn"),
    displayStatusText: byId("displayStatusText"),
    showDisplayBtn: byId("showDisplayBtn"),
    showDisplayLabel: byId("showDisplayLabel"),
    apiInfoText: byId("apiInfoText"),
    apiPortInput: byId("apiPortInput"),
    apiEnabled: byId("apiEnabled"),
    apiEnabledLabel: byId("apiEnabledLabel"),
    textArea: byId("textArea"),
    applyText: byId("applyText"),
    docNameInput: byId("docNameInput"),
    cueMarkers: byId("cueMarkers"),
    docList: byId("docList"),
    playBtn: byId("playBtn"),
    playLabel: byId("playLabel"),
    iconPlay: byId("iconPlay"),
    iconPause: byId("iconPause"),
    resetBtn: byId("resetBtn"),
    speed: byId("speed"),
    speedVal: byId("speedVal"),
    fontSize: byId("fontSize"),
    fontVal: byId("fontVal"),
    mirror: byId("mirror"),
    readyStart: byId("readyStart"),
    showCuePill: byId("showCuePill"),
    colorGroup: byId("colorGroup"),
    widthGroup: byId("widthGroup"),
    widthSelect: byId("widthSelect"),
    textAlignSelect: byId("textAlignSelect"),
    textAlignOptLeft: byId("textAlignOptLeft"),
    textAlignOptCenter: byId("textAlignOptCenter"),
    textAlignOptJustify: byId("textAlignOptJustify"),
    textAlignOptRight: byId("textAlignOptRight"),
    rotateGroup: byId("rotateGroup"),
    previewBox: byId("previewBox"),
    readProgress: byId("readProgress"),
    readProgressFill: byId("readProgressFill"),
    readProgressPct: byId("readProgressPct"),
    readProgressLeft: byId("readProgressLeft"),
    readProgressRate: byId("readProgressRate"),
    previewInner: byId("previewInner"),
    blankWarning: byId("blankWarning"),
    blankWarningText: byId("blankWarningText"),
    blankBtn: byId("blankBtn"),
    blankLabel: byId("blankLabel"),
    blankAutoOff: byId("blankAutoOff"),
    blankAutoOffLabel: byId("blankAutoOffLabel"),
  };

  // ---- UI language ----
  //
  // Only the controller's own interface is translated (the display has
  // almost no chrome of its own, and the script text is the user's
  // content, not UI). The toggle shows the flag of the language you'd
  // switch TO, not the current one — the usual convention for these.
  const I18N = {
    de: {
      resolutionLabel: "Auflösung …",
      resolutionTitle: "Auflösung des Prompter-Bildschirms",
      resolutionText:
        "Normalerweise nicht nötig: Prompter4 läuft bei jeder Auflösung ruckelfrei.\n\n" +
        "Auf einem schwachen Rechner (z. B. mit integrierter Grafik) kann eine tiefere Auflösung des Prompter-Bildschirms Reserven schaffen. Die Bildwiederholrate bleibt dabei, wie sie ist.\n\n" +
        "\"Testen\" stellt die Auflösung sofort um und springt nach 15 Sekunden zurück, wenn du nicht \"Übernehmen\" drückst.",
      connecting: "verbinde…",
      connected: "verbunden",
      disconnected: "getrennt",
      menuFile: "Datei",
      updateNote: (v) => `Update ${v} verfügbar`,
      docsHeader: "Dokumente",
      windows: { look: "Schrift und Text", screen: "Prompter-Bildschirm", net: "Netzwerk-Ausgang", remote: "Fernsteuerung", help: "Hilfe" },
      bigPreview: "Grosse Vorschau",
      bigPreviewTitle: "Text ausblenden, Vorschau im ganzen Fenster (Taste V)",
      splitterTitle: "Ziehen: Text schmaler oder breiter. Doppelklick: zurückstellen",
      shuttleOn: "angeschlossen",
      shuttleOff: "nicht angeschlossen",
      sampleText: "Beispieltext",
      docsEmpty: "Noch keine Dokumente geladen.",
      docDeleteTitle: "Löschen",
      docLockTitle: "Sperren: schützt vor Löschen und Überschreiben",
      docUnlockTitle: "Gesperrt – Klick hebt die Sperre auf",
      docLocked: "gesperrt",
      docCopySuffix: "Kopie",
      textHeader: "Text",
      newText: "Neuer Text",
      loadFile: "Öffnen … (.docx / .txt)",
      saveWord: "Als Word speichern …",
      saveWordFailed: "Datei konnte nicht gespeichert werden: ",
      cueHint: 'Marker: rechte Maustaste im Text. Von Hand (auch in Word): <code>***Name***</code> oder <code>***1|Name***</code>. Sie erscheinen als Knöpfe unter der Vorschau.',
      marker: {
        button: "Marker einfügen …", title: "Marker einfügen", name: "Name", number: "Nummer", ok: "Einfügen",
        before: "Vor: «%s»", atEnd: "Am Ende des Textes",
        exists: "Diesen Marker gibt es schon: %s", changed: "Der Text wurde inzwischen gewechselt. Der Marker wurde nicht eingefügt.",
      },
      readTimeLabel: "Lesezeit:",
      showCuePill: "Sprungmarke im Display anzeigen",
      applyText: "Speichern &amp; an Anzeige senden",
      start: "Start",
      stop: "Stop",
      scrollEnded: "Ende erreicht",
      reset: "Von vorne",
      speedLabel: "Geschwindigkeit",
      speedUnit: "px/s",
      fontSizeLabel: "Schriftgrösse",
      fontSizeUnit: "px",
      orientation: "Drehung",
      stateMirrored: "gespiegelt",
      stateReadyStart: "Textbereit",
      netLabel: "Ausgang",
      netOff: "Aus",
      netLikePrompter: "wie Prompter (gespiegelt/gedreht)",
      netNameTitle: "Name der Quelle (in vMix / OMT- bzw. NDI-Empfänger)",
      netStarting: "startet …",
      netRunning: "sendet {fps} B/s · {rx} Empfänger",
      netDropped: " · {n} Bilder ausgelassen",
      netError: "Fehler: {e}",
      netNoNdi: "NDI nicht installiert (NDI Tools von ndi.video) – OMT geht ohne Zusatz",
      netNdiNote: "NDI nutzt die mit NDI Tools installierte NDI-Laufzeit, sie ist nicht Teil dieses Programms. NDI® ist eine eingetragene Marke von Vizrt NDI AB. OMT (Open Media Transport, MIT-Lizenz) ist eingebaut.",
      mirror: "Spiegelverkehrt",
      readyStart: "Textbereit-Start",
      readyStartTitle: "Kein Schwarzstart",
      colorLabel: "Schriftfarbe",
      colorWhite: "Weiss",
      colorYellow: "Gelb",
      widthLabel: "Textbreite",
      fontFamilyLabel: "Schriftart",
      textAlignLabel: "Textausrichtung",
      textAlignLeft: "Linksbündig",
      textAlignCenter: "Zentriert",
      textAlignJustify: "Blocksatz",
      textAlignRight: "Rechtsbündig",
      displayStatus: "Anzeige läuft automatisch auf dem zweiten Bildschirm.",
      showDisplay: "Anzeige zeigen",
      blank: "Präsentation ausblenden",
      unblank: "Präsentation einblenden",
      blankAutoOff: "Bei Start automatisch wieder einblenden",
      blankWarning: "Prompter-Screen schwarz",
      progLeft: "noch {t}",
      progStopped: "noch {t} (gestoppt)",
      progEnd: "Ende",
      progNoText: "kein Text",
      progRateMeasured: "{r} Silben/s gemessen",
      progRateNominal: "Richtwert {r} Silben/s",
      progLang: "Sprache je Absatz erkannt: {l}",
      progTitle: "Restzeit = noch zu lesende Silben (inkl. Pausen) / Sprechtempo. Das Tempo wird beim Laufen aus dem Text gemessen, der durch die Lesezone geht (über ca. 10 s geglättet); vorher Richtwert. Gesamt bei diesem Tempo: {t}",
      confirmDeleteDoc: "«%s» endgültig löschen?",
      cancel: "Abbrechen",
      uploadFailed: "Datei konnte nicht geladen werden: ",
      sampleTextFailed: "Beispieltext konnte nicht angelegt werden: ",
      unnamedDoc: "Unbenannt",
      switchTo: "Switch to English",
    },
    en: {
      resolutionLabel: "Resolution …",
      resolutionTitle: "Resolution of the prompter screen",
      resolutionText:
        "Normally not needed: Prompter4 runs smoothly at any resolution.\n\n" +
        "On a weak computer (e.g. with integrated graphics) a lower resolution on the prompter screen can free up headroom. The refresh rate stays as it is.\n\n" +
        "\"Test\" switches the resolution right away and reverts after 15 seconds unless you click \"Apply\".",
      connecting: "connecting…",
      connected: "connected",
      disconnected: "disconnected",
      menuFile: "File",
      updateNote: (v) => `Update ${v} available`,
      docsHeader: "Documents",
      windows: { look: "Font and text", screen: "Prompter screen", net: "Network output", remote: "Remote control", help: "Help" },
      bigPreview: "Large preview",
      bigPreviewTitle: "Hide the text, preview in the whole window (key V)",
      splitterTitle: "Drag: text narrower or wider. Double click: reset",
      shuttleOn: "connected",
      shuttleOff: "not connected",
      sampleText: "Sample text",
      docsEmpty: "No documents loaded yet.",
      docDeleteTitle: "Delete",
      docLockTitle: "Lock: protects from deleting and overwriting",
      docUnlockTitle: "Locked – click to unlock",
      docLocked: "locked",
      docCopySuffix: "copy",
      textHeader: "Text",
      newText: "New text",
      loadFile: "Open … (.docx / .txt)",
      saveWord: "Save as Word …",
      saveWordFailed: "Could not save file: ",
      cueHint: 'Markers: right click in the text. By hand (in Word too): <code>***name***</code> or <code>***1|name***</code>. They appear as buttons below the preview.',
      marker: {
        button: "Insert marker …", title: "Insert marker", name: "Name", number: "Number", ok: "Insert",
        before: "Before: \"%s\"", atEnd: "At the end of the text",
        exists: "This marker already exists: %s", changed: "The text has been switched in the meantime. The marker was not inserted.",
      },
      readTimeLabel: "Read time:",
      showCuePill: "Show cue marker on display",
      applyText: "Save &amp; send to display",
      start: "Start",
      stop: "Stop",
      scrollEnded: "End reached",
      reset: "Restart",
      speedLabel: "Speed",
      speedUnit: "px/s",
      fontSizeLabel: "Font size",
      fontSizeUnit: "px",
      orientation: "Rotation",
      stateMirrored: "mirrored",
      stateReadyStart: "ready start",
      netLabel: "Output",
      netOff: "Off",
      netLikePrompter: "like prompter (mirrored/rotated)",
      netNameTitle: "Source name (as seen in vMix / OMT or NDI receivers)",
      netStarting: "starting …",
      netRunning: "sending {fps} fps · {rx} receiver(s)",
      netDropped: " · {n} pictures skipped",
      netError: "Error: {e}",
      netNoNdi: "NDI not installed (NDI Tools from ndi.video) – OMT works without anything extra",
      netNdiNote: "NDI uses the NDI runtime installed with NDI Tools; it is not part of this program. NDI® is a registered trademark of Vizrt NDI AB. OMT (Open Media Transport, MIT licence) is built in.",
      mirror: "Mirrored",
      readyStart: "Ready start",
      readyStartTitle: "No black start",
      colorLabel: "Text colour",
      colorWhite: "White",
      colorYellow: "Yellow",
      widthLabel: "Text width",
      fontFamilyLabel: "Font",
      textAlignLabel: "Alignment",
      textAlignLeft: "Left",
      textAlignCenter: "Center",
      textAlignJustify: "Justify",
      textAlignRight: "Right",
      displayStatus: "The display runs automatically on the second screen.",
      showDisplay: "Show display",
      blank: "Blank presentation screen",
      unblank: "Show presentation screen",
      blankAutoOff: "Auto-unblank on start",
      blankWarning: "prompter screen blanked",
      progLeft: "{t} left",
      progStopped: "{t} left (stopped)",
      progEnd: "End",
      progNoText: "no text",
      progRateMeasured: "{r} syllables/s measured",
      progRateNominal: "estimate {r} syllables/s",
      progLang: "Language detected per paragraph: {l}",
      progTitle: "Remaining = syllables still to read (pauses included) / speaking rate. The rate is measured while running from the text passing the reading line (smoothed over about 10 s); before that an estimate. Whole text at this rate: {t}",
      confirmDeleteDoc: "Permanently delete “%s”?",
      cancel: "Cancel",
      uploadFailed: "Could not load file: ",
      sampleTextFailed: "Could not create sample text: ",
      unnamedDoc: "Untitled",
      switchTo: "Auf Deutsch wechseln",
    },
  };

  const LANG_KEY = "prompter_lang";
  let lang = localStorage.getItem(LANG_KEY) === "en" ? "en" : "de";
  let connState = "connected"; // in-process bridge — effectively always connected once the page has loaded

  function t(key) {
    return I18N[lang][key];
  }

  function applyLanguage() {
    const d = I18N[lang];
    document.documentElement.lang = lang;
    el.resolutionBtn.textContent = d.resolutionLabel;
    el.resolutionBtn.title = d.resolutionTitle;
    el.connLabel.textContent = d[connState];
    applyWindowTexts(d);
    el.textHeader.textContent = d.textHeader;
    byId("docsHeader").textContent = d.docsHeader;
    byId("sampleTextBtn").textContent = d.sampleText;
    byId("markerBtn").textContent = d.marker.button;
    el.cueHint.innerHTML = d.cueHint;
    el.showCuePillLabel.textContent = d.showCuePill;
    el.applyText.innerHTML = d.applyText;
    el.playLabel.textContent = playing ? d.stop : d.start;
    el.resetLabel.textContent = d.reset;
    el.speedLabelText.textContent = d.speedLabel;
    el.speedUnitText.textContent = d.speedUnit;
    el.fontSizeLabelText.textContent = d.fontSizeLabel;
    el.fontSizeUnitText.textContent = d.fontSizeUnit;
    el.orientationLabel.textContent = d.orientation;
    updateMenuState();
    el.mirrorLabel.textContent = d.mirror;
    el.readyStartWrap.title = d.readyStartTitle;
    el.readyStartLabel.textContent = d.readyStart;
    el.colorLabelText.textContent = d.colorLabel;
    el.widthLabelText.textContent = d.widthLabel;
    byId("fontFamilyLabelText").textContent = d.fontFamilyLabel;
    el.textAlignOptLeft.textContent = d.textAlignLeft;
    el.textAlignOptCenter.textContent = d.textAlignCenter;
    el.textAlignOptJustify.textContent = d.textAlignJustify;
    el.textAlignOptRight.textContent = d.textAlignRight;
    byId("colorWhiteLabel").textContent = d.colorWhite;
    byId("colorYellowLabel").textContent = d.colorYellow;
    byId("textAlignLabel").textContent = d.textAlignLabel;
    el.displayStatusText.textContent = d.displayStatus;
    el.showDisplayLabel.textContent = d.showDisplay;
    el.blankLabel.textContent = blanked ? d.unblank : d.blank;
    el.blankAutoOffLabel.textContent = d.blankAutoOff;
    el.blankWarningText.textContent = d.blankWarning;
    renderProgress();
    el.readTimeLabelText.textContent = d.readTimeLabel;
    fillHelp();
    el.langToggle.textContent = lang === "de" ? "EN" : "DE";
    el.langToggle.title = d.switchTo;
    refreshDocs(); // doc-list "empty" placeholder / delete titles are localized too
    refreshApiInfo(); // its label text is localized too
    byId("netLabelText").textContent = d.netLabel;
    byId("netOptOff").textContent = d.netOff;
    byId("netLikePrompterLabel").textContent = d.netLikePrompter;
    byId("netName").title = d.netNameTitle;
    renderNetStatus();
    updateReadTime(el.textArea.value);
  }

  el.langToggle.addEventListener("click", () => {
    lang = lang === "de" ? "en" : "de";
    localStorage.setItem(LANG_KEY, lang);
    applyLanguage();
  });

  let playing = false;
  let scrollEnded = false;
  let blanked = false;
  let rotate = 0;
  let activeDocId = null;

  // ---- Floating windows ----
  //
  // Each menu entry has its own real window (ControllerForm.Floating.cs).
  // The first time, window.open() creates it and window.html calls
  // floatReady(), which moves the panel "fw-<key>" over: same process, same
  // origin, so the handlers and references in this script keep working.
  // Closing only hides the window. Size in CSS pixels.
  const WINDOWS = {
    look: { w: 420, h: 300 },
    screen: { w: 420, h: 270 },
    net: { w: 420, h: 260 },
    remote: { w: 520, h: 640, resizable: true },
    help: { w: 780, h: 720, resizable: true },
  };
  const floats = {}; // key -> its window, once created
  const openWindows = new Set();
  const menuButtons = [...document.querySelectorAll("[data-window]")];

  window.floatReady = (win) => {
    const key = win.name.replace(/^p4-/, "");
    if (!WINDOWS[key]) return;
    floats[key] = win;
    win.document.documentElement.lang = lang;
    win.document.body.appendChild(byId("fw-" + key)); // adopts the panel
    win.document.addEventListener("pointerdown", () => bridgeRequest("closeFileMenu"));
    win.document.addEventListener("keydown", (e) => {
      if (e.key === "Escape") { e.preventDefault(); hideWindow(key); return; }
      // The help is for reading (Space scrolls it); in all other windows the
      // prompter keys work like in the main window.
      if (key !== "help") onKey(e);
    });
  };

  async function showWindow(key) {
    if (key === "help") {
      if (playing) return; // not while the prompter runs (Peter)
      fillHelp();
      refreshApiInfo().finally(fillHelp);
    }
    if (key === "remote") refreshApiInfo();
    if (!floats[key]) window.open("window.html", "p4-" + key);
    const { w, h, resizable } = WINDOWS[key];
    await bridgeRequest("showWindow", { key, w, h, resizable: !!resizable });
  }
  function hideWindow(key) {
    const win = floats[key];
    if (win && win.document.activeElement) win.document.activeElement.blur(); // commits a typed name/port
    bridgeRequest("hideWindow", { key });
  }
  socket.on("window_state", ({ key, open }) => {
    if (open) openWindows.add(key); else openWindows.delete(key);
    menuButtons.forEach((b) => { if (b.dataset.window === key) b.setAttribute("aria-pressed", String(open)); });
  });
  menuButtons.forEach((b) => {
    b.setAttribute("aria-pressed", "false");
    b.addEventListener("click", () => {
      b.blur(); // Space must start the prompter, not press this again
      if (openWindows.has(b.dataset.window)) hideWindow(b.dataset.window); else showWindow(b.dataset.window);
    });
  });

  // "File": a native menu, for the same reason as the windows.
  const fileMenuBtn = byId("fileMenuBtn");
  let fileMenuOpen = false;
  let fileMenuPressed = false; // was it open when the mouse went down on its button?
  document.addEventListener("pointerdown", (e) => {
    fileMenuPressed = fileMenuOpen && fileMenuBtn.contains(e.target);
    bridgeRequest("closeFileMenu"); // also the right-click menu of the text box
  }, true);
  fileMenuBtn.addEventListener("click", async () => {
    fileMenuBtn.blur();
    if (fileMenuPressed) { fileMenuPressed = false; return; } // second click closes
    const r = fileMenuBtn.getBoundingClientRect();
    fileMenuOpen = true;
    fileMenuBtn.setAttribute("aria-expanded", "true");
    let id = null;
    try {
      id = await bridgeRequest("fileMenu", {
        x: r.left, y: r.bottom, dpr: window.devicePixelRatio || 1,
        items: [
          { id: "new", label: t("newText") }, { id: "open", label: t("loadFile") },
          { id: "save", label: t("saveWord") },
        ],
      });
    } finally {
      fileMenuOpen = false;
      fileMenuBtn.setAttribute("aria-expanded", "false");
    }
    const action = { new: newText, open: openFile, save: saveAsWord }[id];
    if (action) action();
  });

  function applyWindowTexts(d) {
    byId("menuFileLabel").textContent = d.menuFile;
    menuButtons.forEach((b) => { b.textContent = d.windows[b.dataset.window]; });
    bigPreviewBtn.textContent = d.bigPreview;
    bigPreviewBtn.title = d.bigPreviewTitle;
    byId("splitter").title = d.splitterTitle;
    bridgeRequest("windowTitles", d.windows);
    bridgeRequest("language", { lang }).catch(() => {}); // the Mac version has no such request
    renderVersion();
    Object.values(floats).forEach((w) => { w.document.documentElement.lang = lang; });
    renderShuttle();
  }

  // ---- Help text ----
  const helpEl = byId("fw-help");
  let apiUrl = "http://<prompter-pc>:8090"; // set by refreshApiInfo, used in the examples
  let apiRunning = false;
  function fillHelp() {
    helpEl.querySelectorAll(".hbody").forEach((b) => { b.hidden = b.dataset.lang !== lang; });
    helpEl.querySelectorAll("pre.ex, .hbody p code").forEach((c) => {
      c.dataset.tpl = c.dataset.tpl || c.textContent;
      if (c.dataset.tpl.includes("{URL}")) c.textContent = c.dataset.tpl.split("{URL}").join(apiUrl);
    });
    const off = apiRunning ? "" : (lang === "de" ? "   (API ist ausgeschaltet)" : "   (API is off)");
    byId("helpUrlDe").textContent = apiUrl + off;
    byId("helpUrlEn").textContent = apiUrl + off;
    updateHelpButton();
  }
  function updateHelpButton() {
    const btn = menuButtons.find((b) => b.dataset.window === "help");
    btn.disabled = playing;
    btn.title = !playing ? "" : (lang === "de" ? "Hilfe ist gesperrt, solange der Prompter läuft" : "Help is locked while the prompter runs");
  }

  // ---- What is switched on ----
  // Named at the right end of the menu bar, so a mirrored/rotated prompter
  // never hides in a closed window (in words, not by colour).
  function updateMenuState() {
    const parts = [];
    if (el.mirror.checked) parts.push(t("stateMirrored"));
    if (rotate) parts.push(rotate + "°");
    if (el.readyStart.checked) parts.push(t("stateReadyStart"));
    if (netInfo && netInfo.mode !== "off") parts.push(netInfo.mode.toUpperCase());
    const txt = parts.join(" · ");
    byId("menuState").textContent = txt;
    byId("menuState").title = txt;
  }

  // ---- Large preview (text hidden) and the line between text and preview ----
  const BIG_KEY = "prompter4_bigPreview";
  const SPLIT_KEY = "prompter4_split";
  const SPLIT_DEFAULT = 38; // % of the window for the text
  const bigPreviewBtn = byId("bigPreviewBtn");
  const layoutEl = byId("layout");
  function setBigPreview(on) {
    document.body.classList.toggle("big-preview", on);
    bigPreviewBtn.setAttribute("aria-pressed", String(on));
    localStorage.setItem(BIG_KEY, on ? "1" : "0");
    fitPreview();
  }
  function toggleBigPreview() { setBigPreview(!document.body.classList.contains("big-preview")); }
  bigPreviewBtn.addEventListener("click", () => { bigPreviewBtn.blur(); toggleBigPreview(); });
  function setSplit(pct) {
    pct = Math.max(20, Math.min(60, pct));
    layoutEl.style.setProperty("--split", pct + "%");
    localStorage.setItem(SPLIT_KEY, String(pct));
    fitPreview();
  }
  const splitter = byId("splitter");
  splitter.addEventListener("pointerdown", (e) => {
    e.preventDefault();
    splitter.setPointerCapture(e.pointerId);
    // Measured from the left edge of the text, keeping the distance between
    // pointer and line, so the line stays under the pointer.
    const css = getComputedStyle(layoutEl);
    const left = parseFloat(css.paddingLeft);
    const width = layoutEl.clientWidth - left - parseFloat(css.paddingRight);
    const grab = left + e.clientX - splitter.getBoundingClientRect().left;
    const move = (m) => setSplit(((m.clientX - grab) / width) * 100);
    const up = () => {
      splitter.removeEventListener("pointermove", move);
      splitter.removeEventListener("pointerup", up);
      splitter.removeEventListener("pointercancel", up);
    };
    splitter.addEventListener("pointermove", move);
    splitter.addEventListener("pointerup", up);
    splitter.addEventListener("pointercancel", up);
  });
  splitter.addEventListener("dblclick", () => setSplit(SPLIT_DEFAULT));

  // ---- Live preview scaling ----
  //
  // The placeholder inside the preview box takes the prompter screen's real
  // aspect ratio (asked from the C# host); the native preview window over
  // the box shows the picture of the real output, centred.
  let refDims = [1280, 720];

  // At 90/270 the picture is portrait-shaped (shown upright, never rotated).
  function effectiveRefDims() {
    const [w, h] = refDims;
    return (rotate === 90 || rotate === 270) ? [h, w] : [w, h];
  }

  function fitPreview() {
    // The box itself takes the prompter's aspect ratio, as large as the
    // space left in .preview-wrap allows (no black bars around the picture).
    const [refW, refH] = effectiveRefDims();
    const box = el.previewBox;
    const wrap = box.parentElement;
    const border = box.offsetWidth - box.clientWidth;
    const availW = wrap.clientWidth - border;
    const bar = el.readProgress;
    const barH = bar ? bar.offsetHeight + (parseFloat(getComputedStyle(bar).marginTop) || 0) : 0;
    const availH = wrap.getBoundingClientRect().bottom - box.getBoundingClientRect().top - border - barH;
    const scale = Math.max(0, Math.min(availW / refW, availH / refH));
    const w = Math.floor(refW * scale), h = Math.floor(refH * scale);
    box.style.width = w + border + "px";
    box.style.height = h + border + "px";
    if (bar) bar.style.width = w + border + "px";
    el.previewInner.style.width = w + "px";
    el.previewInner.style.height = h + "px";
    reportPreviewRect();
  }

  // Prompter4: the live preview is a native window (a picture of the real
  // prompter output) laid exactly over the inside of the preview box. The
  // host needs to know where that box is, in CSS pixels of this page plus
  // the device pixel ratio, and the localized "blanked" warning text it
  // draws itself (HTML can't sit on top of a native window). Sent whenever
  // the layout may have moved, plus once a second as a safety net.
  let lastPreviewRect = "";
  function reportPreviewRect() {
    const box = el.previewBox;
    const r = box.getBoundingClientRect();
    const visible = box.offsetParent !== null && box.clientWidth > 0 && box.clientHeight > 0;
    const msg = {
      x: r.left + box.clientLeft,
      y: r.top + box.clientTop,
      w: visible ? box.clientWidth : 0,
      h: visible ? box.clientHeight : 0,
      dpr: window.devicePixelRatio || 1,
      blankText: el.blankWarningText.textContent,
    };
    const key = JSON.stringify(msg);
    if (key === lastPreviewRect) return;
    lastPreviewRect = key;
    socket.emit("preview_rect", msg);
  }

  async function refreshPreviewDims() {
    try {
      const b = await bridgeRequest("getDisplayBounds");
      if (b && b.w > 0 && b.h > 0) refDims = [b.w, b.h];
    } catch (err) {
      // Keep the previous/default dims — non-critical.
    }
    fitPreview();
  }

  // ---- Remote control API info ----
  //
  // Shown so the operator knows what to point Companion (or curl, or
  // anything else speaking plain HTTP GET) at — the host itself decides
  // which of this machine's addresses are actually reachable.
  async function refreshApiInfo() {
    try {
      const info = await bridgeRequest("getApiInfo");
      el.apiEnabled.checked = !!(info && info.running);
      apiRunning = !!(info && info.running);
      if (info && info.port && info.addresses && info.addresses.length) {
        const lanAddr = info.addresses.find((a) => a !== "127.0.0.1") || info.addresses[0];
        apiUrl = `http://${lanAddr}:${info.port}`;
      }
      if (info && info.port && !isFocused(el.apiPortInput)) {
        el.apiPortInput.value = String(info.port);
      }
      el.apiInfoText.title = "";
      if (info && info.error) {
        // e.g. the port is already taken by something else — surfaced as-is
        // (the host already localizes it), distinct from the plain
        // "switched off" case below.
        el.apiInfoText.textContent = info.error;
        el.apiInfoText.classList.add("api-error");
        return;
      }
      el.apiInfoText.classList.remove("api-error");
      if (!info || !info.running || !info.addresses || !info.addresses.length) {
        el.apiInfoText.textContent = "";
        return;
      }
      // Just one address on the visible line to keep this row on a single
      // line — prefer a real LAN address (what a Companion box on another
      // device actually needs) over localhost. The full list is still one
      // hover away via the title attribute.
      const lan = info.addresses.find((a) => a !== "127.0.0.1");
      const primary = lan || info.addresses[0];
      el.apiInfoText.textContent = `http://${primary}:${info.port}`;
      el.apiInfoText.title = info.addresses.map((a) => `http://${a}:${info.port}`).join("\n");
    } catch (err) {
      el.apiInfoText.textContent = "";
    }
  }

  // The operator's own kill switch: turns the HTTP control server off
  // entirely (not just "ignore requests") whenever outside/LAN access to
  // this machine shouldn't be able to control the app. Persisted on the
  // host side so it survives a restart too.
  el.apiEnabled.addEventListener("change", async () => {
    try {
      await bridgeRequest("setApiEnabled", { enabled: el.apiEnabled.checked });
    } catch (err) {
      // Non-critical — refreshApiInfo below will reflect whatever actually happened.
    }
    refreshApiInfo();
  });

  // Editable in case the default port is already taken by something else on
  // this machine — changing it restarts the server on the new port (still
  // remembered across restarts).
  function sanitizePortInput(input) {
    const digitsOnly = input.value.replace(/\D/g, "").slice(0, 5);
    if (digitsOnly !== input.value) input.value = digitsOnly;
  }
  el.apiPortInput.addEventListener("input", () => sanitizePortInput(el.apiPortInput));
  el.apiPortInput.addEventListener("change", async () => {
    sanitizePortInput(el.apiPortInput);
    const port = Number(el.apiPortInput.value);
    if (port >= 1 && port <= 65535) {
      try {
        await bridgeRequest("setApiPort", { port });
      } catch (err) {
        // Non-critical — refreshApiInfo below will reflect whatever actually happened.
      }
    }
    refreshApiInfo();
  });

  // ---- OMT / NDI output (NetOutput.cs, 3.0.0.13) ----
  //
  // One of the two (or off), in addition to the prompter monitor. Settings
  // are kept by the host (net-output.json), which also starts the output at
  // program start; the page only shows and changes them. Status comes with
  // the 2-second frame stats ("net_output_status").
  var netInfo = null; // var: applyLang() calls renderNetStatus() before this runs
  const netEls = {
    mode: byId("netMode"),
    format: byId("netFormat"),
    name: byId("netName"),
    like: byId("netLikePrompter"),
    status: byId("netStatus"),
  };
  function fillNetControls(info) {
    if (!info) return;
    netEls.mode.value = info.mode;
    netEls.format.value = (info.height >= 1080 ? "1080" : "720") + "-" + (info.rate50 ? "50" : "60");
    if (!isFocused(netEls.name)) netEls.name.value = info.name;
    netEls.like.checked = !!info.likePrompter;
    const off = info.mode === "off";
    netEls.format.disabled = off;
    netEls.name.disabled = off;
    netEls.like.disabled = off;
  }
  function renderNetStatus() {
    if (!netEls.status) return;
    const d = I18N[lang];
    const n = netInfo;
    let txt = "";
    if (n && n.mode !== "off") {
      if (n.error) txt = d.netError.replace("{e}", n.error);
      else if (n.mode === "ndi" && n.ndiAvailable === false) txt = d.netNoNdi;
      else if (!n.running) txt = d.netStarting;
      else {
        txt = d.netRunning.replace("{fps}", n.fps.toFixed(1)).replace("{rx}", n.receivers);
        if (n.dropped > 0) txt += d.netDropped.replace("{n}", n.dropped);
      }
    }
    netEls.status.textContent = txt;
    netEls.status.classList.toggle("api-error", !!(n && n.error));
    netEls.status.title = n && n.mode !== "off" ? (n.address ? n.address + "\n" : "") + d.netNdiNote : d.netNdiNote;
  }
  function applyNetInfo(info) {
    netInfo = info;
    fillNetControls(info);
    renderNetStatus();
    updateMenuState();
  }
  async function refreshNetOutput() {
    try { applyNetInfo(await bridgeRequest("getNetOutput")); } catch (err) { /* non-critical */ }
  }
  async function saveNetOutput() {
    const [h, r] = netEls.format.value.split("-");
    const payload = {
      mode: netEls.mode.value,
      name: netEls.name.value.trim(),
      height: Number(h),
      rate50: r === "50",
      likePrompter: netEls.like.checked,
    };
    try { applyNetInfo(await bridgeRequest("setNetOutput", payload)); } catch (err) { refreshNetOutput(); }
  }
  netEls.mode.addEventListener("change", saveNetOutput);
  netEls.format.addEventListener("change", saveNetOutput);
  netEls.like.addEventListener("change", saveNetOutput);
  netEls.name.addEventListener("change", saveNetOutput);
  netEls.name.addEventListener("keydown", (e) => { if (e.key === "Enter") netEls.name.blur(); e.stopPropagation(); });
  socket.on("net_output_status", (info) => { if (info) applyNetInfo(info); });

  // Actual installed version + company, read straight from the exe's own
  // assembly metadata (AppInfo.cs) — the same source the window title bar
  // uses, so this label can never drift out of sync with a real release
  // the way a hand-typed string in this HTML file used to.
  var appInfo = null, updateVersion = ""; // var: applyLanguage() calls renderVersion()
  function renderVersion() {
    if (!appInfo) return;
    el.versionTag.textContent = `version ${appInfo.version} | ${updateVersion ? "" : appInfo.company}`;
    if (!updateVersion) return;
    // A newer version takes the place of the company name; the click opens
    // the update window again (also when asking at the start is switched off).
    const note = document.createElement("button");
    note.id = "updateNote";
    note.tabIndex = -1;
    note.textContent = I18N[lang].updateNote(updateVersion);
    note.addEventListener("mousedown", (e) => e.preventDefault()); // keeps the focus where it is
    note.addEventListener("click", () => bridgeRequest("showUpdate"));
    el.versionTag.appendChild(note);
  }
  socket.on("update_available", (d) => { updateVersion = (d && d.version) || ""; renderVersion(); });

  async function refreshAppInfo() {
    try {
      const info = await bridgeRequest("getAppInfo");
      if (!info) return;
      appInfo = info;
      renderVersion();
    } catch (err) {
      // Non-critical — the tag just stays blank.
    }
  }

  // Clock like the other fast video programs: date and time of this PC,
  // under the version line (date in the UI language).
  const clockEl = byId("clock");
  function clockTick() {
    const d = new Date(), p = (n) => String(n).padStart(2, "0");
    const day = d.toLocaleDateString(lang === "en" ? "en-GB" : "de-CH",
      { weekday: "short", day: "numeric", month: "short", year: "numeric" });
    clockEl.textContent = `${day}   ${p(d.getHours())}:${p(d.getMinutes())}:${p(d.getSeconds())}`;
  }
  clockTick();
  setInterval(clockTick, 500);

  // A few preferences live in this browser's localStorage and are pushed to
  // the host once on connect, so they're remembered next session too. The
  // display itself is view-only and never touched directly, so this
  // browser (the controller) is the right place to own "what I usually
  // start with".
  const START_MODE_KEY = "prompter_startMode";
  const SPEED_KEY = "prompter_speed";
  const FONT_KEY = "prompter_fontSize";
  const SHOW_CUE_PILL_KEY = "prompter_showCuePill";
  const TEXT_COLOR_KEY = "prompter_textColor";
  const TEXT_WIDTH_KEY = "prompter_textWidthPct";
  const MIRROR_KEY = "prompter_mirror";
  const ROTATE_KEY = "prompter_rotate";
  const TEXT_ALIGN_KEY = "prompter_textAlign";
  const FONT_FAMILY_KEY = "prompter_fontFamily";
  const BLANK_AUTOOFF_KEY = "prompter_blankAutoOff";

  const storedStartMode = localStorage.getItem(START_MODE_KEY);
  const storedSpeed = localStorage.getItem(SPEED_KEY);
  const storedFontSize = localStorage.getItem(FONT_KEY);
  const storedShowCuePill = localStorage.getItem(SHOW_CUE_PILL_KEY); // "true" | "false" | null (= default on)
  const storedTextColor = localStorage.getItem(TEXT_COLOR_KEY);
  const storedTextWidth = localStorage.getItem(TEXT_WIDTH_KEY);
  const storedMirror = localStorage.getItem(MIRROR_KEY); // "true" | "false" | null (= default off)
  const storedRotate = localStorage.getItem(ROTATE_KEY);
  const storedTextAlign = localStorage.getItem(TEXT_ALIGN_KEY);
  const storedFontFamily = localStorage.getItem(FONT_FAMILY_KEY); // null = Arial (default after install)
  const storedBlankAutoOff = localStorage.getItem(BLANK_AUTOOFF_KEY); // "true" | "false" | null (= default off)

  if (storedStartMode === "ready") el.readyStart.checked = true;
  if (storedSpeed) { el.speed.value = storedSpeed; el.speedVal.textContent = storedSpeed; }
  if (storedFontSize) { el.fontSize.value = storedFontSize; el.fontVal.textContent = storedFontSize; }
  if (storedShowCuePill === "false") el.showCuePill.checked = false;
  if (storedTextColor) setColorButtons(storedTextColor);
  if (storedTextWidth) setWidthSelect(Number(storedTextWidth));
  if (storedMirror === "true") el.mirror.checked = true;
  if (storedRotate) setRotateButtons(Number(storedRotate));
  if (storedTextAlign) setTextAlignSelect(storedTextAlign);
  if (storedFontFamily) setFontFamilySelect(storedFontFamily);
  if (storedBlankAutoOff === "true") el.blankAutoOff.checked = true;

  setSplit(Number(localStorage.getItem(SPLIT_KEY)) || SPLIT_DEFAULT);
  setBigPreview(localStorage.getItem(BIG_KEY) === "1");

  function setPlaying(next) {
    // The prompter starting (button, Shuttle, API, Stream Deck) closes the
    // help: nobody reads it on air.
    if (next && !playing && openWindows.has("help")) hideWindow("help");
    playing = next;
    updateHelpButton();
    el.playBtn.setAttribute("aria-pressed", String(playing));
    // While stopped because the scroll naturally reached the end of the
    // text (as opposed to the operator pressing Stop), say so explicitly —
    // otherwise the button just silently goes back to "Start" and looks
    // identical to any other stopped state, easy to miss mid-broadcast.
    el.playLabel.textContent = playing ? t("stop") : (scrollEnded ? t("scrollEnded") : t("start"));
    // Not ".hidden =": an <svg> has no such property, both signs were on the button.
    el.iconPlay.toggleAttribute("hidden", playing);
    el.iconPause.toggleAttribute("hidden", !playing);
  }

  function setBlanked(next) {
    blanked = next;
    el.blankBtn.setAttribute("aria-pressed", String(blanked));
    el.blankLabel.textContent = blanked ? t("unblank") : t("blank");
    el.blankWarning.hidden = !blanked;
  }

  function setColorButtons(hex) {
    el.colorGroup.querySelectorAll(".colorbtn").forEach((b) => {
      b.classList.toggle("active", b.dataset.color === hex);
    });
  }

  function setWidthSelect(pct) {
    el.widthSelect.value = String(pct);
  }

  function setTextAlignSelect(align) {
    el.textAlignSelect.value = align;
  }

  function setFontFamilySelect(family) {
    const sel = byId("fontFamilySelect");
    sel.value = family;
    if (sel.value !== family) sel.value = "Arial"; // unknown name → default
  }

  function setRotateButtons(deg) {
    rotate = deg;
    el.rotateGroup.querySelectorAll(".rotbtn").forEach((b) => {
      b.classList.toggle("active", Number(b.dataset.deg) === deg);
    });
    fitPreview();
  }

  function send(partial) {
    socket.emit("control", partial);
  }

  // ---- Bridge lifecycle ----

  socket.on("connect", () => {
    el.connDot.className = "dot dot--on";
    connState = "connected";
    el.connLabel.textContent = t("connected");
    const initial = {};
    if (storedStartMode) initial.startMode = storedStartMode;
    if (storedSpeed) initial.speed = Number(storedSpeed);
    if (storedFontSize) initial.fontSize = Number(storedFontSize);
    if (storedShowCuePill !== null) initial.showCuePill = storedShowCuePill === "true";
    if (storedTextColor) initial.textColor = storedTextColor;
    if (storedTextWidth) initial.textWidthPct = Number(storedTextWidth);
    if (storedMirror !== null) initial.mirror = storedMirror === "true";
    if (storedRotate) initial.rotate = Number(storedRotate);
    if (storedTextAlign) initial.textAlign = storedTextAlign;
    if (storedFontFamily) initial.fontFamily = storedFontFamily;
    if (storedBlankAutoOff !== null) initial.blankAutoOff = storedBlankAutoOff === "true";
    if (Object.keys(initial).length) send(initial);
    refreshPreviewDims();
    refreshApiInfo();
    refreshAppInfo();
    refreshNetOutput();
  });

  socket.on("state_update", (s) => {
    if (typeof s.text === "string" && document.activeElement !== el.textArea) {
      el.textArea.value = s.text;
      renderCues(s.text);
    } else if (typeof s.text === "string" && el.textArea.value === "") {
      el.textArea.value = s.text;
      renderCues(s.text);
    }
    // Read before setPlaying() so its label logic sees the up-to-date
    // value even when both fields arrive together (display.js reports them
    // in the same control push the instant the scroll finishes).
    if (typeof s.scrollEnded === "boolean") scrollEnded = s.scrollEnded;
    if (typeof s.playing === "boolean") setPlaying(s.playing);
    else if (typeof s.scrollEnded === "boolean") setPlaying(playing); // only the label changes
    if (typeof s.speed === "number") {
      el.speed.value = s.speed;
      el.speedVal.textContent = s.speed;
    }
    if (typeof s.fontSize === "number") {
      el.fontSize.value = s.fontSize;
      el.fontVal.textContent = s.fontSize;
    }
    if (typeof s.mirror === "boolean") el.mirror.checked = s.mirror;
    if (typeof s.rotate === "number") setRotateButtons(s.rotate);
    if (typeof s.startMode === "string") el.readyStart.checked = s.startMode === "ready";
    updateMenuState();
    if (typeof s.showCuePill === "boolean") el.showCuePill.checked = s.showCuePill;
    if (typeof s.textColor === "string") setColorButtons(s.textColor);
    if (typeof s.textWidthPct === "number") setWidthSelect(s.textWidthPct);
    if (typeof s.textAlign === "string") setTextAlignSelect(s.textAlign);
    if (typeof s.fontFamily === "string") setFontFamilySelect(s.fontFamily);
    if (typeof s.activeDocId !== "undefined") {
      activeDocId = s.activeDocId;
      highlightActiveDoc();
      updateActiveDocLabel();
    }
    if (typeof s.blanked === "boolean") setBlanked(s.blanked);
    if (typeof s.blankAutoOff === "boolean") el.blankAutoOff.checked = s.blankAutoOff;
  });

  socket.on("documents_update", refreshDocs);

  // Fired by DisplayForm whenever Windows reports a display-configuration
  // change (e.g. the operator changes the second monitor's resolution
  // while the app is running) — re-fetch its actual size so the preview's
  // aspect ratio (and reading-line arrow position) stays correct instead
  // of quietly going stale.
  socket.on("display_bounds_changed", refreshPreviewDims);

  el.showDisplayBtn.addEventListener("click", async () => {
    await bridgeRequest("showDisplay");
    refreshPreviewDims();
  });

  // Opens a small native WinForms popup (see AppHub's "showResolution"
  // and Forms/ResolutionForm.cs) to change the prompter screen's
  // resolution, rather than an in-page popover — a real window the
  // operator can move/close is clearer than a dropdown fighting for space
  // in the topbar.
  el.resolutionBtn.addEventListener("click", () => {
    bridgeRequest("showResolution", { title: t("resolutionTitle"), body: t("resolutionText"), lang });
  });

  // Reflects AppHub's ShuttleXpressService.IsConnected — pushed once on
  // load (see RegisterControllerView) and again on every plug/unplug.
  // In words, the layout picture below it is dimmed while nothing is there.
  var shuttleConnected = false; // var: applyLanguage() renders it too
  function renderShuttle() {
    byId("shuttleState").textContent = shuttleConnected ? t("shuttleOn") : t("shuttleOff");
    byId("shuttleImg").classList.toggle("is-off", !shuttleConnected);
  }
  socket.on("shuttle_status", (data) => { shuttleConnected = !!(data && data.connected); renderShuttle(); });

  // Measured frame rate of the real output window (display.js reports it
  // every 2 s via AppHub). Lost frames in the last 2 s are appended as
  // "· n ✕" so a stutter is visible as a number, not just a feeling.
  const outputRateEl = byId("outputRate");
  socket.on("frame_stats", (s) => {
    if (!outputRateEl || !s || typeof s.hz !== "number") return;
    // Wrong clock: the output window is animated at a different rate than
    // the prompter monitor actually shows (measured on a 240 Hz laptop:
    // 238 Hz against 59.94 Hz → regular stutter). Shown as "⚠ … ≠ …" in
    // bold, not by colour alone.
    const mismatch = typeof s.outputHz === "number" && s.outputHz > 0 && Math.abs(s.hz - s.outputHz) > 2;
    let txt;
    if (mismatch) {
      txt = "⚠ " + Math.round(s.hz) + " ≠ " + s.outputHz.toFixed(2) + " Hz";
    } else {
      txt = s.hz.toFixed(2) + " Hz";
      if (s.drops > 0) txt += " · " + s.drops + " ✕";
    }
    outputRateEl.textContent = txt;
    outputRateEl.classList.toggle("is-warning", mismatch);
    const outTxt = typeof s.outputHz === "number" ? s.outputHz.toFixed(2) : "?";
    outputRateEl.title = lang === "en"
      ? `Output: measured ${s.hz.toFixed(2)} Hz, prompter monitor ${outTxt} Hz, jitter ±${s.jitterMs} ms, lost frames (2 s): ${s.drops || 0}` +
        (mismatch ? "\nThe output runs on another monitor's clock — set the main screen to the same refresh rate as the prompter monitor (e.g. 60 Hz instead of 240 Hz)." : "")
      : `Ausgabe: gemessen ${s.hz.toFixed(2)} Hz, Prompter-Bildschirm ${outTxt} Hz, Schwankung ±${s.jitterMs} ms, verlorene Bilder (2 s): ${s.drops || 0}` +
        (mismatch ? "\nDie Ausgabe läuft im Takt eines anderen Bildschirms — Hauptbildschirm auf die gleiche Bildrate wie den Prompter-Bildschirm stellen (z. B. 60 Hz statt 240 Hz)." : "");
  });

  // Reading progress + remaining speaking time under the preview. The host
  // (AppHub.Native.cs) weighs the live script in syllables incl. pauses and
  // measures the speaker's rate while the prompter runs.
  var lastProgress = null; // var: applyLang() may call renderProgress() before this line ran
  function renderProgress() {
    const p = lastProgress;
    const d = I18N[lang];
    if (!el.readProgress || !d) return;
    if (!p || !p.hasText) {
      el.readProgressFill.style.width = "0";
      el.readProgressPct.textContent = "";
      el.readProgressLeft.textContent = p ? d.progNoText : "";
      el.readProgressRate.textContent = "";
      el.readProgress.title = "";
      return;
    }
    el.readProgressFill.style.width = p.pct + "%";
    el.readProgressPct.textContent = Math.floor(p.pct) + " %" + (p.languages ? " · " + p.languages : "");
    const t = formatMinutesSeconds(p.remainingSec);
    el.readProgressLeft.textContent = p.atEnd ? d.progEnd : (p.playing ? d.progLeft : d.progStopped).replace("{t}", t);
    const r = p.rate.toFixed(1);
    el.readProgressRate.textContent = (p.measured ? d.progRateMeasured : d.progRateNominal).replace("{r}", r);
    el.readProgress.title = d.progTitle.replace("{t}", formatMinutesSeconds(p.totalSec)) +
      (p.languages ? "\n" + d.progLang.replace("{l}", p.languages) : "");
  }
  socket.on("progress", (p) => { lastProgress = p; renderProgress(); renderReadTime(); });

  // ---- Document management ----
  //
  // Every import (and every "Text übernehmen" click) is saved under
  // documents/index.json next to the app, independent of where the source
  // file came from (so it survives a removed USB stick, etc). Same
  // filenames never overwrite each other — each save is its own
  // timestamped entry — and the currently active one is highlighted, so
  // it's always unambiguous which version is actually live on the display.

  function escapeHtml(s) {
    return s.replace(/[&<>"']/g, (c) => ({
      "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;",
    }[c]));
  }

  // ---- Cue markers ----
  //
  // "***label***" (or "***order|name***") anywhere in the text — typeable
  // directly here, or in Word before import — becomes a jump-to button.
  // display.js parses the identical syntax independently from the same
  // text, so there's nothing to keep in sync beyond the text itself.

  const CUE_REGEX = /\*\*\*(.+?)\*\*\*/g;

  function parseCues(text) {
    const cues = [];
    let match;
    CUE_REGEX.lastIndex = 0;
    while ((match = CUE_REGEX.exec(text)) !== null) {
      const raw = match[1];
      const pipeIdx = raw.indexOf("|");
      cues.push(pipeIdx >= 0
        ? { label: raw, order: raw.slice(0, pipeIdx), name: raw.slice(pipeIdx + 1) }
        : { label: raw, order: null, name: raw });
    }
    return cues;
  }

  function renderCues(text) {
    const cues = parseCues(text);
    el.cueMarkers.innerHTML = "";
    for (const cue of cues) {
      const btn = document.createElement("button");
      btn.type = "button";
      btn.className = "cue-chip";
      btn.innerHTML = (cue.order ? `<span class="num">${escapeHtml(cue.order)}</span>` : "") + escapeHtml(cue.name);
      btn.addEventListener("click", () => {
        socket.emit("jump_cue", { label: cue.label });
      });
      el.cueMarkers.appendChild(btn);
    }
    updateReadTime(text);
  }

  el.textArea.addEventListener("input", () => renderCues(el.textArea.value));

  // ---- Insert marker (right click in the text box, or its button) ----

  const numberOf = (label) => {
    const s = label.split("|")[0].trim();
    return /^\d+(\.\d+)*$/.test(s) ? s.split(".").map(Number) : null;
  };
  const isBefore = (a, b) => {
    for (let i = 0; i < Math.max(a.length, b.length); i++) {
      if (i >= a.length) return true;
      if (i >= b.length) return false;
      if (a[i] !== b[i]) return a[i] < b[i];
    }
    return false;
  };

  /// Number for a marker at text position pos: the next whole number if it
  /// still fits before the following marker, else one level finer (1.1
  /// between 1 and 2). "" if nothing fits (before a marker 0).
  function suggestNumber(text, pos) {
    let prev = null, next = null;
    const used = [];
    for (const m of text.matchAll(CUE_REGEX)) {
      const n = numberOf(m[1]);
      if (!n) continue;
      used.push(n);
      if (m.index < pos) prev = n; else next ||= n;
    }
    const isFree = (n) => !used.some((u) => u.join(".") === n.join("."));
    const from = prev || [0];
    if (next && !isBefore(from, next)) next = prev ? null : next; // numbers out of order: just count on
    if (!next) {
      const n = [from[0] + 1];
      while (!isFree(n)) n[0]++;
      return n.join(".");
    }
    for (let d = 1; d <= from.length; d++) {
      const n = from.slice(0, d);
      n[d - 1]++;
      while (isBefore(n, next) && !isFree(n)) n[d - 1]++;
      if (isBefore(n, next)) return n.join(".");
    }
    if (!prev) return isBefore([0], next) && isFree([0]) ? "0" : "";
    const n = [...from, 1];
    while (!isBefore(n, next)) n.splice(from.length, 0, 0); // 1.0.1 between 1 and 1.1
    while (!isFree(n)) n.push(1);
    return n.join(".");
  }

  /// Never inside a word or another marker.
  function markerPlace(text, pos) {
    for (const m of text.matchAll(CUE_REGEX)) {
      if (pos > m.index && pos < m.index + m[0].length) return m.index + m[0].length;
    }
    if (/\S/.test(text[pos] || " ")) while (pos > 0 && /[^\s*]/.test(text[pos - 1])) pos--;
    return pos;
  }

  let markerOpen = false;
  async function insertMarker() {
    const box = el.textArea;
    if (markerOpen) { bridgeRequest("insertMarker", {}); return; } // to the front
    const text = box.value;
    const m = I18N[lang].marker;
    const pos = markerPlace(text, box.selectionStart);
    const after = text.slice(pos).replace(CUE_REGEX, " ").replace(/\s+/g, " ").trim();
    markerOpen = true;
    box.readOnly = true; // the place must still be right when the name is typed
    let answer;
    try {
      answer = await bridgeRequest("insertMarker", {
        title: m.title, nameLabel: m.name, numberLabel: m.number, ok: m.ok, cancel: t("cancel"),
        number: suggestNumber(text, pos),
        place: after ? m.before.replace("%s", () => after.length > 40 ? after.slice(0, 40).trimEnd() + " …" : after) : m.atEnd,
      });
    } finally {
      markerOpen = false;
      box.readOnly = false;
    }
    if (!answer) return;
    if (box.value !== text) { showError(m.changed); return; }
    const clean = (s) => s.replace(/[*|\s]+/g, " ").trim();
    const name = clean(answer.name), number = clean(answer.number);
    if (!name && !number) return;
    const label = number && name ? number + "|" + name : number || name;
    if (parseCues(text).some((c) => c.label === label)) { showError(m.exists.replace("%s", () => (number + " " + name).trim())); return; }
    box.focus();
    box.setSelectionRange(pos, pos);
    document.execCommand("insertText", false, "***" + label + "***"); // Ctrl+Z takes it back; fires "input"
    await saveAndSend(); // one step, not two (Peter 2026-12-31)
  }
  byId("markerBtn").addEventListener("click", (e) => { e.currentTarget.blur(); insertMarker(); });
  socket.on("insert_marker", insertMarker);

  // ---- Reading time estimate ----
  //
  // Same weighting as the progress bar under the preview (host side,
  // SpeechWeight.EstimateScript): syllables + pauses, language detected per
  // paragraph, cue markers left out. Shown as "DE: 3:07" or, for a mixed
  // script, "DE: 2:40 · FR: 0:30 = 3:10", at the rate the bar uses (the
  // speaker's measured rate once the prompter has run, else the estimate).
  // Replaces the old words-per-minute fields (WPM 130/155, 2026-12-07).
  // var, not let: applyLang()/renderCues() run before this line at start-up.
  var lastEstimate = null;
  var estimateTimer = 0;

  function renderReadTime() {
    const e = lastEstimate;
    if (!el.readTimeValue) return;
    if (!e || !e.parts || e.parts.length === 0) { el.readTimeValue.textContent = "–"; return; }
    const rate = lastProgress && lastProgress.rate > 0 ? lastProgress.rate : e.nominalRate;
    const all = e.parts.reduce((s, p) => s + p.units, 0);
    // Tiny shares (a name, a short quote) would only clutter the line.
    const shown = e.parts.filter((p) => p.units >= all * 0.05);
    let txt = shown.map((p) => p.lang + ": " + formatMinutesSeconds(p.units / rate)).join(" · ");
    if (shown.length > 1 || shown.length < e.parts.length) txt += " = " + formatMinutesSeconds(all / rate);
    el.readTimeValue.textContent = txt;
  }
  socket.on("read_estimate", (e) => { lastEstimate = e; renderReadTime(); });

  function formatMinutesSeconds(totalSeconds) {
    const rounded = Math.max(0, Math.round(totalSeconds));
    const m = Math.floor(rounded / 60);
    const s = rounded % 60;
    return `${m}:${String(s).padStart(2, "0")}`;
  }

  // Typing: ask the host once the text has been still for 300 ms.
  function updateReadTime(text) {
    clearTimeout(estimateTimer);
    estimateTimer = setTimeout(() => socket.emit("estimate_text", { text }), 300);
  }

  function formatTimestamp(iso) {
    const d = new Date(iso);
    const pad = (n) => String(n).padStart(2, "0");
    return `${pad(d.getDate())}.${pad(d.getMonth() + 1)}.${d.getFullYear()} ${pad(d.getHours())}:${pad(d.getMinutes())}`;
  }

  function highlightActiveDoc() {
    el.docList.querySelectorAll(".doc-item").forEach((li) => {
      li.classList.toggle("active", li.dataset.id === activeDocId);
    });
  }

  // Which document Apply / save would currently overwrite — resolved from
  // the last-fetched doc list rather than carried alongside activeDocId
  // itself, since the server side only ever tracks the id, not the name.
  // Guarded against clobbering an in-progress rename, same as the textArea
  // pattern elsewhere.
  let docListCache = [];
  function setDocNameInput(name) {
    if (document.activeElement !== el.docNameInput) el.docNameInput.value = name || "";
  }
  function updateActiveDocLabel() {
    const doc = docListCache.find((d) => d.id === activeDocId);
    setDocNameInput(doc ? doc.name : "");
  }

  function renderDocList(list) {
    // Stay where the operator has scrolled to; a new document is on top.
    const known = new Set(docListCache.map((d) => d.id));
    const scroll = (list || []).some((d) => !known.has(d.id)) ? 0 : el.docList.scrollTop;
    docListCache = list || [];
    el.docList.innerHTML = "";
    if (!list || list.length === 0) {
      const li = document.createElement("li");
      li.className = "doc-empty";
      li.textContent = t("docsEmpty");
      el.docList.appendChild(li);
      updateActiveDocLabel();
      return;
    }
    for (const doc of list) {
      const li = document.createElement("li");
      li.className = "doc-item" + (doc.id === activeDocId ? " active" : "");
      li.dataset.id = doc.id;
      li.innerHTML = `
        <div class="doc-item-main">
          <span class="doc-name">${escapeHtml(doc.name)}</span>
          <span class="doc-time">${formatTimestamp(doc.updatedAt)}${doc.locked ? ` · <b>${escapeHtml(t("docLocked"))}</b>` : ""}</span>
        </div>
        <button class="doc-lock" type="button" aria-pressed="${!!doc.locked}" title="${escapeHtml(t(doc.locked ? "docUnlockTitle" : "docLockTitle"))}" aria-label="${escapeHtml(t(doc.locked ? "docUnlockTitle" : "docLockTitle"))}">
          <svg viewBox="0 0 24 24"><path d="${doc.locked ? "M7.5 11V7.5a4.5 4.5 0 0 1 9 0V11" : "M7.5 11V6.5a4.5 4.5 0 0 1 8.6-1.8"}" stroke="currentColor" stroke-width="2" fill="none" stroke-linecap="round"/><rect x="5" y="11" width="14" height="10" rx="2" stroke="currentColor" stroke-width="2" fill="${doc.locked ? "currentColor" : "none"}"/></svg>
        </button>
        <button class="doc-delete" type="button" title="${escapeHtml(t("docDeleteTitle"))}" aria-label="${escapeHtml(t("docDeleteTitle"))}"${doc.locked ? " disabled" : ""}>
          <svg viewBox="0 0 24 24"><path d="M6 6l12 12M18 6L6 18" stroke="currentColor" stroke-width="2.4" fill="none" stroke-linecap="round"/></svg>
        </button>`;
      el.docList.appendChild(li);
    }
    el.docList.scrollTop = scroll;
    updateActiveDocLabel();
  }

  async function refreshDocs() {
    try {
      const list = await bridgeRequest("listDocuments");
      renderDocList(list);
    } catch (err) {
      // Non-critical — the list just stays as-is until the next successful refresh.
    }
  }

  el.docList.addEventListener("click", async (e) => {
    const item = e.target.closest(".doc-item");
    if (!item) return;
    const id = item.dataset.id;
    const delBtn = e.target.closest(".doc-delete");
    const lockBtn = e.target.closest(".doc-lock");
    (delBtn || lockBtn)?.blur(); // Space must start the prompter, not press this again

    if (lockBtn) {
      await bridgeRequest("lockDocument", { id, locked: lockBtn.getAttribute("aria-pressed") !== "true" });
      return; // documents_update redraws the list
    }

    if (delBtn) {
      const name = docListCache.find((d) => d.id === id)?.name || "";
      if (!(await bridgeRequest("message", { text: t("confirmDeleteDoc").replace("%s", () => name), ok: t("docDeleteTitle"), cancel: t("cancel") }))) return;
      await bridgeRequest("deleteDocument", { id });
      if (activeDocId === id) activeDocId = null;
      refreshDocs();
      return;
    }

    const doc = await bridgeRequest("getDocument", { id });
    if (!doc) return;
    el.textArea.value = doc.text;
    renderCues(doc.text);
    activeDocId = doc.id;
    send({ text: doc.text, activeDocId });
    highlightActiveDoc();
    updateActiveDocLabel();
  });

  refreshDocs();

  // ---- UI wiring ----

  el.applyText.addEventListener("click", saveAndSend);
  async function saveAndSend() {
    const text = el.textArea.value;
    const name = el.docNameInput.value.trim() || t("unnamedDoc");
    try {
      if (activeDocId) {
        // A locked document stays as it is; a change comes back as a copy.
        const doc = await bridgeRequest("saveDocument", { id: activeDocId, text, name, copySuffix: t("docCopySuffix") });
        activeDocId = doc.id;
        setDocNameInput(doc.name);
      } else {
        const doc = await bridgeRequest("createDocument", { text, name });
        activeDocId = doc.id;
        setDocNameInput(name);
      }
      highlightActiveDoc();
    } catch (err) {
      // Save failed — still push live so the display updates.
      send({ text });
    }
  }

  // Clears the editor and drops activeDocId, so the next Apply creates a
  // brand-new document instead of silently overwriting whatever was
  // selected before — the actual bug being fixed here (typing straight
  // into the textarea previously always saved over the last-loaded/last-
  // active document, however important it was).
  function newText() {
    el.textArea.value = "";
    renderCues("");
    activeDocId = null;
    el.docNameInput.value = "";
    highlightActiveDoc();
    if (document.body.classList.contains("big-preview")) setBigPreview(false); // the text box must be there to type
    el.textArea.focus();
  }

  // Never alert()/confirm(): the page's own dialogs lie under the native preview.
  function showError(text) { bridgeRequest("message", { text, ok: "OK" }); }

  async function openFile() {
    try {
      const doc = await bridgeRequest("uploadFile");
      if (!doc) return; // dialog cancelled
      el.textArea.value = doc.text;
      renderCues(doc.text);
      activeDocId = doc.id;
      setDocNameInput(doc.name);
      highlightActiveDoc();
      refreshDocs();
    } catch (err) {
      showError(t("uploadFailed") + err.message);
    }
  }

  async function saveAsWord() {
    try {
      const name = (el.docNameInput.value.trim() || t("unnamedDoc")).replace(/\.(docx|txt)$/i, "");
      await bridgeRequest("saveAsWord", { text: el.textArea.value, name: `${name}.docx` });
    } catch (err) {
      showError(t("saveWordFailed") + err.message);
    }
  }

  // Two independent texts, not a literal translation of one another — the
  // English version is written to actually land as funny in English idiom,
  // matching the German's deadpan tone rather than transcribing it word
  // for word.
  const SAMPLE_TEXT_DE = `***1|Anfang***
Mein weitgereister Vater sagt immer:
„Egal wohin du reist, miete einen Wagen bei Hertz oder Avis“

Liebe Hertz Vermietung

Zuallererst, wir waren und sind uns bewusst, dass wir den Wagen jederzeit gegen ein besseres Modell hätten tauschen können.

Unsere Reservierungsnummer lautete F964425xxxx
***2|Intro***
Wir durften in unserem Urlaub von einem freundlichen Mitarbeiter am Hertz-Schalter den Schlüssel für ein besonderes Auto entgegennehmen.
Erstaunlicherweise öffneten sich nicht alle Türen beim Drehen des Schlüssels.
Feststellung, dieses Auto verfügt über keine Zentralverriegelung?
Beim Einladen der Koffer war schnell klar, der Kofferraum war zu klein, also Rücklehne umlegen.
Dies war einfach, da die Rücklehne in vorsorglicher Weise über keine Verriegelung mehr verfügte und sich durch leichtes Drücken umlegen liess.
Das Auto bedankte sich mit leisem Quietschen der hinteren Federn über die Beladung.
Wir fuhren los und nahmen als Erstes die vielen ungewohnten Geräusche wahr, die wir sonst beim Autofahren nicht so kennen.
Das rührte wohl auch vom ungewöhnlichen Federungssystem her, das Bodenwellen versuchte mit akustischen Mitteln zu bekämpfen. Dies wurde aber zum Teil von den Reifen wettgemacht, welche, vermutlich auch vorsorglich, mit sehr wenig Luft gefüllt waren. Auch war der vordere rechte Reifen mit viel Profil versehen, wohl um das fehlende Profil der anderen Reifen auszugleichen.

Da lohnte sich zum ersten Mal der Blick auf den Kilometerstand. 84'000 km.

Gefahren von Touristen auf einer Insel mit gerade mal 50 Kilometern Länge ist dies eine grossartige Leistung. Leider konnten wir nicht feststellen, wann dieses Auto gebaut wurde, da es über keinerlei Wagenpapiere verfügte. Allerdings muss es ein biblisches Alter haben. Wir sahen nicht mehr viele gleichartige Auto-Kollegen mit der gleichen Retroform.
Fröhlich nahm unser Wägelchen mit freudigen Geräuschen jegliche Steigung der hügeligen Landschaft. Dabei kamen immer wieder die feuchtigkeitsspendenden Sitzüberzüge aus Plastik in Aktion, welche das Interieur massiv aufwerteten.

Leider konnten wir den hinteren Sitzbezug nicht richtig befestigen, da die Rücklehne beim Bremsen wieder mal wieder umkippte.
***3|Firmennamen***
Irgendwann haben wir uns dann auch über Ihren neuen Firmennamen gewundert. Diese Marke ist in Europa wohl erst im Aufbau begriffen. Könnte es sich eventuell um die neue Budget- oder Eco-Line von Hertz handeln?

Wir sind etwa dreimal um die kleine Insel gefahren und mussten zweimal tanken.
Die erdölverarbeitenden Länder sind Ihnen dafür ewig dankbar.

Nun, unser Vorschlag, dieser kleine Wagen hat wohl sein Gnadenbrot verdient und sollte seinen Lebensabend bei irgendeinem älteren Ehepaar verbringen können, welches nur noch am Sonntag zu seinen Enkeln fährt.

Aber definitiv ist das kein Auto für die Hertz-Mietwagenflotte.

Freundliche Grüsse`;

  const SAMPLE_TEXT_EN = `***1|Beginning***
My well-travelled father always says:
"Wherever you go, rent a car from Hertz or Avis."

Dear Hertz Rental Team,

First of all, we were — and still are — fully aware that we could have swapped the car for a better model at any time.

Our reservation number was F964425xxxx
***2|Intro***
On our vacation, a friendly Hertz counter attendant handed us the keys to a rather special car.
Astonishingly, not all the doors opened when we turned the key.
Conclusion: this particular car simply doesn't come with central locking?
Loading the suitcases quickly revealed the trunk was too small — so, fold down the back seat.
That turned out to be easy, since the backrest had, quite thoughtfully, lost its latch entirely and folded flat at the slightest touch.
The car thanked us for the extra cargo with a gentle squeak from the rear springs.
We set off and immediately noticed a whole orchestra of unfamiliar noises we don't usually associate with driving.
That was probably down to the car's unconventional suspension system, which tries to fight potholes with sound effects instead. The tires made up for some of it, though — presumably also as a precaution, they were filled with very little air. The front right tire, meanwhile, had plenty of tread, no doubt to make up for the other three having none.

That's when we first thought to check the odometer. 84,000 km.

For a car driven by tourists around an island just 50 kilometers long, that's quite an achievement. Unfortunately we couldn't determine when this car was actually built, since it came without any registration papers. It must, however, be of biblical age — we didn't spot many other cars with the same retro silhouette still on the road.
Our little car cheerfully tackled every hill in the landscape with enthusiastic sound effects of its own. Throughout, the moisture-generous plastic seat covers did their part, elevating the interior to truly special levels of comfort.

Unfortunately we never managed to properly reattach the rear seat cover, since the backrest kept flopping over again every time we braked.
***3|Company name***
At some point we also found ourselves wondering about your new brand name. That particular label still seems to be finding its footing in Europe. Could this perhaps be Hertz's new Budget or Eco line?

We drove around the small island roughly three times and had to refuel twice.
The oil-producing nations of the world thank you eternally.

In any case, our suggestion: this little car has surely earned its retirement, and should spend its golden years with some elderly couple who only takes it out on Sundays to visit the grandchildren.

But it is, quite definitively, not a car for the Hertz rental fleet.

Kind regards`;

  byId("sampleTextBtn").addEventListener("click", (e) => { e.currentTarget.blur(); insertSampleText(); });
  async function insertSampleText() {
    const sampleText = lang === "en" ? SAMPLE_TEXT_EN : SAMPLE_TEXT_DE;
    try {
      const doc = await bridgeRequest("createDocument", { text: sampleText, name: t("sampleText") });
      el.textArea.value = doc.text;
      renderCues(doc.text);
      activeDocId = doc.id;
      setDocNameInput(doc.name);
      highlightActiveDoc();
      refreshDocs();
    } catch (err) {
      showError(t("sampleTextFailed") + err.message);
    }
  }

  el.playBtn.addEventListener("click", () => {
    setPlaying(!playing);
    send({ playing });
  });

  el.resetBtn.addEventListener("click", () => {
    setPlaying(false);
    send({ playing: false });
    socket.emit("reset");
  });

  el.speed.addEventListener("input", () => {
    el.speedVal.textContent = el.speed.value;
    localStorage.setItem(SPEED_KEY, el.speed.value);
    send({ speed: Number(el.speed.value) });
  });

  el.fontSize.addEventListener("input", () => {
    el.fontVal.textContent = el.fontSize.value;
    localStorage.setItem(FONT_KEY, el.fontSize.value);
    send({ fontSize: Number(el.fontSize.value) });
  });

  el.mirror.addEventListener("change", () => {
    localStorage.setItem(MIRROR_KEY, String(el.mirror.checked));
    send({ mirror: el.mirror.checked });
  });

  el.blankBtn.addEventListener("click", () => {
    send({ blanked: !blanked });
  });

  el.blankAutoOff.addEventListener("change", () => {
    localStorage.setItem(BLANK_AUTOOFF_KEY, String(el.blankAutoOff.checked));
    send({ blankAutoOff: el.blankAutoOff.checked });
  });

  el.readyStart.addEventListener("change", () => {
    const mode = el.readyStart.checked ? "ready" : "black";
    localStorage.setItem(START_MODE_KEY, mode);
    send({ startMode: mode });
  });

  el.showCuePill.addEventListener("change", () => {
    localStorage.setItem(SHOW_CUE_PILL_KEY, String(el.showCuePill.checked));
    send({ showCuePill: el.showCuePill.checked });
  });

  el.rotateGroup.addEventListener("click", (e) => {
    const btn = e.target.closest(".rotbtn");
    if (!btn) return;
    const deg = Number(btn.dataset.deg);
    setRotateButtons(deg);
    localStorage.setItem(ROTATE_KEY, String(deg));
    send({ rotate: deg });
  });

  el.colorGroup.addEventListener("click", (e) => {
    const btn = e.target.closest(".colorbtn");
    if (!btn) return;
    const hex = btn.dataset.color;
    setColorButtons(hex);
    localStorage.setItem(TEXT_COLOR_KEY, hex);
    send({ textColor: hex });
  });

  el.widthSelect.addEventListener("change", () => {
    const pct = Number(el.widthSelect.value);
    localStorage.setItem(TEXT_WIDTH_KEY, String(pct));
    send({ textWidthPct: pct });
  });

  el.textAlignSelect.addEventListener("change", () => {
    const align = el.textAlignSelect.value;
    localStorage.setItem(TEXT_ALIGN_KEY, align);
    send({ textAlign: align });
  });

  // Font family: remembered like the other look settings, so the next start
  // comes back with it (Arial until another one is picked).
  byId("fontFamilySelect").addEventListener("change", (e) => {
    const family = e.target.value;
    localStorage.setItem(FONT_FAMILY_KEY, family);
    send({ fontFamily: family });
  });

  // ---- Keyboard shortcuts (ignored while typing in the textarea) ----

  const STEP_SPEED = 10;
  const STEP_FONT = 4;

  function clamp(v, min, max) { return Math.min(max, Math.max(min, v)); }

  document.addEventListener("keydown", onKey);
  // Also called for keys pressed in a floating window (floatReady).
  function onKey(e) {
    const focused = e.target.ownerDocument && e.target.ownerDocument.activeElement;
    const tag = focused && focused.tagName;
    if (tag === "TEXTAREA" || tag === "INPUT" || tag === "SELECT") return;
    // Only the bare keys (Shift = bigger step): Ctrl+R must not rotate the picture.
    if (e.ctrlKey || e.altKey || e.metaKey) return;

    switch (e.key) {
      case " ":
        e.preventDefault();
        el.playBtn.click();
        break;
      case "ArrowRight":
        e.preventDefault();
        if (e.shiftKey) {
          el.fontSize.value = clamp(Number(el.fontSize.value) + STEP_FONT, 20, 140);
          el.fontSize.dispatchEvent(new Event("input"));
        } else {
          el.speed.value = clamp(Number(el.speed.value) + STEP_SPEED, 10, 500);
          el.speed.dispatchEvent(new Event("input"));
        }
        break;
      case "ArrowLeft":
        e.preventDefault();
        if (e.shiftKey) {
          el.fontSize.value = clamp(Number(el.fontSize.value) - STEP_FONT, 20, 140);
          el.fontSize.dispatchEvent(new Event("input"));
        } else {
          el.speed.value = clamp(Number(el.speed.value) - STEP_SPEED, 10, 500);
          el.speed.dispatchEvent(new Event("input"));
        }
        break;
      // Manually pages through the text — some operators prefer this over
      // (or alongside) continuous auto-scroll. Plain arrow = one line,
      // Shift+arrow = nearly a full screen (see nudgeStep in display.js).
      // Relayed to the display via a plain "nudge_scroll" event (see
      // AppHub/display.js); there's no scroll-position state to track here
      // since it only ever lives client-side in display.js's own
      // animation loop.
      case "ArrowUp":
        e.preventDefault();
        socket.emit("nudge_scroll", { direction: -1, unit: e.shiftKey ? "page" : "line" });
        break;
      case "ArrowDown":
        e.preventDefault();
        socket.emit("nudge_scroll", { direction: 1, unit: e.shiftKey ? "page" : "line" });
        break;
      case "m":
      case "M":
        el.mirror.checked = !el.mirror.checked;
        el.mirror.dispatchEvent(new Event("change"));
        break;
      case "r":
      case "R": {
        const next = (rotate + 90) % 360;
        setRotateButtons(next);
        localStorage.setItem(ROTATE_KEY, String(next));
        send({ rotate: next });
        break;
      }
      case "v":
      case "V":
        toggleBigPreview();
        break;
    }
  }

  // Mousewheel adjusts speed: over the sliders always, anywhere in
  // the window while the prompter is running (then the presenter's speed
  // matters more than scrolling the text or the document list). While
  // stopped, the wheel scrolls text and list as usual, and over the preview
  // the prompter text (OnPreviewWheel in AppHub.Native.cs).
  function wheelSpeed(deltaY) {
    if (!deltaY) return;
    const delta = deltaY > 0 ? -STEP_SPEED : STEP_SPEED;
    el.speed.value = clamp(Number(el.speed.value) + delta, 10, 500);
    el.speed.dispatchEvent(new Event("input"));
  }
  const controlsPanel = byId("stageSide");
  document.addEventListener("wheel", (e) => {
    if (!playing && !controlsPanel.contains(e.target)) return;
    e.preventDefault();
    wheelSpeed(e.deltaY);
  }, { passive: false, capture: true });
  // The live preview is a native window over the controls panel; it hands
  // its wheel over via the host (see PreviewHost in ControllerForm.cs).
  socket.on("preview_wheel", (d) => wheelSpeed(d && d.deltaY));

  // The box is sized from the wrap's space (fitPreview), so watch the wrap.
  new ResizeObserver(fitPreview).observe(el.previewBox.parentElement);
  // fitPreview also reports the rect (only sent when it changed). Re-fit on
  // window resize, after load and once a second: the first fit can run
  // before the layout settles (box stayed 2×2 px until the next resize),
  // and moving the window to another monitor must re-fit too.
  window.addEventListener("resize", fitPreview);
  window.addEventListener("load", fitPreview);
  window.addEventListener("scroll", reportPreviewRect, true);
  requestAnimationFrame(fitPreview);
  setInterval(fitPreview, 1000);

  applyLanguage();
})();
