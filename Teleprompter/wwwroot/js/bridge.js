// Replaces socket.io-client. Two channels are supported:
//
// 1. window.chrome.webview — the real WebView2 bridge to C#, available in
//    whichever page is the *top-level* document of a WebView2 control
//    (ControllerForm's page, DisplayForm's page). This is where
//    C#-originated events/responses normally arrive.
//
// 2. Plain window.postMessage — WebView2 does NOT forward
//    chrome.webview messages into iframes automatically, so the live
//    preview (an iframe inside controller.html showing display.html) is
//    fed by controller.js relaying the same events into the iframe via
//    iframe.contentWindow.postMessage(...). Both channels carry the exact
//    same { kind, event, data } / { kind, id, ok, data } shapes, and a
//    MessageEvent's .data property means the same handler works for both.
//
// Exposes the same surface controller.js/display.js already call:
//   const socket = io();
//   socket.on(event, cb)
//   socket.emit(event, data)
// plus a small promise-based request/response helper (window.bridgeRequest)
// used to replace the old fetch() calls to the Flask backend.
(function () {
  const listeners = {};
  const pending = {};
  let reqCounter = 0;

  function dispatch(event, data) {
    (listeners[event] || []).forEach((cb) => {
      try { cb(data); } catch (err) { console.error("bridge listener error", err); }
    });
  }

  function handleIncoming(msg) {
    if (!msg || typeof msg !== "object") return;
    if (msg.kind === "event") {
      dispatch(msg.event, msg.data);
    } else if (msg.kind === "response") {
      const p = pending[msg.id];
      if (!p) return;
      delete pending[msg.id];
      if (msg.ok) p.resolve(msg.data);
      else p.reject(new Error(msg.error || "request failed"));
    }
  }

  function hasWebView() {
    return !!(window.chrome && window.chrome.webview);
  }

  if (hasWebView()) {
    window.chrome.webview.addEventListener("message", (e) => handleIncoming(e.data));
  }
  // Harmless to always register this too: nothing posts plain window
  // messages to a top-level page, only to an iframe's contentWindow.
  window.addEventListener("message", (e) => handleIncoming(e.data));

  function post(obj) {
    if (hasWebView()) {
      window.chrome.webview.postMessage(obj);
    } else {
      console.warn("bridge: window.chrome.webview not available (not running inside WebView2?)", obj);
    }
  }

  function bridgeRequest(action, payload) {
    return new Promise((resolve, reject) => {
      const id = "r" + (++reqCounter) + "_" + Date.now();
      pending[id] = { resolve, reject };
      post({ kind: "request", id, action, payload: payload === undefined ? {} : payload });
    });
  }

  function io() {
    const socket = {
      on(event, cb) {
        (listeners[event] = listeners[event] || []).push(cb);
        return socket;
      },
      emit(event, data) {
        post({ kind: "event", event, data: data === undefined ? null : data });
        return socket;
      },
    };
    // Real socket.io fires "connect" asynchronously after the handshake;
    // callers rely on that ordering (they attach .on("connect", ...) right
    // after calling io()), so defer this to the next tick too.
    setTimeout(() => dispatch("connect", null), 0);
    return socket;
  }

  window.io = io;
  window.bridgeRequest = bridgeRequest;
})();
