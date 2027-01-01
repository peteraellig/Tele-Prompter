using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Web.WebView2.WinForms;

namespace Teleprompter.Services;

/// <summary>
/// Everything the Flask backend used to do, minus the network: owns the
/// shared state, the document store, the controller's WebView2 and the
/// native prompter output, and is the single place that decides who gets
/// which message. ControllerForm forwards its raw WebMessageReceived JSON
/// here; the native output is fed directly (see AppHub.Native.cs).
///
/// Wire format (JSON), matching wwwroot/js/bridge.js:
///   event:    { kind: "event", event: "control"|"reset"|"jump_cue", data }
///   request:  { kind: "request", id, action, payload }
///   response: { kind: "response", id, ok, data } | { kind: "response", id, ok: false, error }
/// </summary>
public partial class AppHub
{
    private readonly PrompterState _state = new();
    private readonly DocumentStore _docs;
    private readonly string _lastActivePath;
    private readonly string _apiEnabledPath;
    private readonly StreamDeckService _deck = new();
    private readonly ShuttleXpressService _shuttle = new();
    private readonly HttpApiService _api;
    private bool _apiEnabledIntent;
    private WebView2? _controllerView;
    private readonly Updater _updater;

    public Forms.NativeOutputForm? DisplayForm { get; private set; }
    public Forms.ControllerForm? ControllerForm { get; set; }

    /// <summary>Runs <paramref name="action"/> on the WinForms UI thread —
    /// required before touching anything that ends up calling into a
    /// WebView2 control (PostWebMessageAsJson etc.), which throws if called
    /// from a background thread. Used by both the Stream Deck key handler
    /// and the HTTP API, since both fire on their own background
    /// threads.</summary>
    public void InvokeOnUiThread(Action action)
    {
        var owner = ControllerForm;
        if (owner != null && !owner.IsDisposed && owner.InvokeRequired) owner.Invoke(action);
        else action();
    }

    /// <summary>--uitest: leave Stream Deck and ShuttleXpress alone (a normal
    /// instance may be using them).</summary>
    public static bool DevicesDisabled { get; set; }

    public AppHub(string baseDir)
    {
        _docs = new DocumentStore(Path.Combine(baseDir, "documents"));
        _lastActivePath = Path.Combine(baseDir, "documents", "last-active.json");
        _apiEnabledPath = Path.Combine(baseDir, "documents", "api-enabled.json");
        RestoreLastActiveDoc();

        _updater = new Updater(version => PostEvent(_controllerView, "update_available", new { version }), () => ControllerForm?.Close());

        _deck.KeyPressed += OnStreamDeckKeyPressed;
        _deck.ConnectionChanged += connected => { if (connected) RefreshStreamDeckKeys(); };
        if (!DevicesDisabled) _deck.StartHotplugWatch();

        _shuttle.ShuttleRingChanged += OnShuttleRingChanged;
        _shuttle.JogWheelTurned += OnShuttleJogTurned;
        _shuttle.ButtonPressed += OnShuttleButtonPressed;
        // Fires on the WinForms hotplug timer, already the UI thread — same
        // as the Stream Deck's ConnectionChanged above, no marshaling needed.
        _shuttle.ConnectionChanged += connected => PostEvent(_controllerView, "shuttle_status", new { connected });
        if (!DevicesDisabled) _shuttle.StartHotplugWatch();

        var (enabled, port) = ReadApiPreferences();
        _apiEnabledIntent = enabled;
        _api = new HttpApiService(this, port);
        // Off by default only if the operator explicitly turned it off last
        // time (see the Controller's API on/off switch) — otherwise it
        // starts automatically like before.
        if (enabled) _api.Start();
    }

    private (bool Enabled, int Port) ReadApiPreferences()
    {
        try
        {
            if (!File.Exists(_apiEnabledPath)) return (true, 8090);
            var json = File.ReadAllText(_apiEnabledPath);
            var saved = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json, JsonOpts.Default);
            if (saved == null) return (true, 8090);

            var enabled = saved.TryGetValue("enabled", out var enabledEl) && enabledEl.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? enabledEl.GetBoolean() : true;
            var port = saved.TryGetValue("port", out var portEl) && portEl.ValueKind == JsonValueKind.Number
                ? portEl.GetInt32() : 8090;
            return (enabled, port);
        }
        catch
        {
            // Corrupt or unreadable — default to enabled on the default port, same as a fresh install.
            return (true, 8090);
        }
    }

    private void SaveApiPreferences(bool enabled, int port)
    {
        try
        {
            File.WriteAllText(_apiEnabledPath, JsonSerializer.Serialize(new { enabled, port }, JsonOpts.Default));
        }
        catch
        {
            // Non-critical — worst case, next start falls back to the defaults.
        }
    }

    // On a fresh start PrompterState always seeds the bilingual welcome
    // text, since it has no memory of its own — so whichever document was
    // last applied/loaded gets re-applied here, straight into the initial
    // state, before either window's WebView2 has connected. Silently falls
    // back to the welcome text if nothing was ever applied yet, or the
    // referenced document was since deleted.
    private void RestoreLastActiveDoc()
    {
        try
        {
            if (!File.Exists(_lastActivePath)) return;
            var json = File.ReadAllText(_lastActivePath);
            var saved = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json, JsonOpts.Default);
            if (saved == null || !saved.TryGetValue("activeDocId", out var idEl)) return;
            var id = idEl.GetString();
            if (string.IsNullOrEmpty(id)) return;

            var doc = _docs.Get(id);
            if (doc == null) return;

            _state.ApplyControl(new Dictionary<string, JsonElement>
            {
                ["text"] = JsonSerializer.SerializeToElement(doc.Text, JsonOpts.Default),
                ["activeDocId"] = JsonSerializer.SerializeToElement(doc.Id, JsonOpts.Default),
            });
        }
        catch
        {
            // Corrupt or unreadable — just keep the default welcome text.
        }
    }

    private void SaveLastActiveDoc(string activeDocId)
    {
        try
        {
            var json = JsonSerializer.Serialize(new { activeDocId }, JsonOpts.Default);
            File.WriteAllText(_lastActivePath, json);
        }
        catch
        {
            // Non-critical — worst case, next start falls back to the welcome text.
        }
    }

    public void Shutdown()
    {
        StopNativeStats();
        StopNetOutput();
        // Let the sender go away cleanly before the native output is disposed.
        try { _netChain.Wait(3500); } catch { }
        _deck.ClearAllKeys();
        _deck.Dispose();
        _shuttle.Dispose();
        _api.Dispose();
    }

    public void RegisterControllerView(WebView2 view)
    {
        _controllerView = view;
        PostEvent(view, "state_update", _state.Snapshot());
        PostEvent(view, "shuttle_status", new { connected = _shuttle.IsConnected });
        PostEvent(view, "update_available", new { version = _updater.Version });
    }

    /// <summary>Tells the controller its live-preview iframe's cached size
    /// (from "getDisplayBounds") is stale — called by DisplayForm whenever
    /// the OS reports a display-configuration change (e.g. the operator
    /// changes the second monitor's resolution while the app is already
    /// running). Without this, the preview keeps the old aspect ratio and
    /// the reading-line arrow/cue positions stop lining up with the real
    /// screen until the app is restarted.</summary>
    public void NotifyDisplayBoundsChanged()
    {
        PostEvent(_controllerView, "display_bounds_changed", null);
    }

    /// <summary>A floating window was opened or closed (its own ✕, Esc, or
    /// the menu): the page marks its menu entry.</summary>
    public void OnFloatingWindow(string key, bool open) =>
        PostEvent(_controllerView, "window_state", new { key, open });

    /// <summary>"Insert marker" in the right-click menu of the text box.</summary>
    public void OnInsertMarker() => PostEvent(_controllerView, "insert_marker", null);

    public async void HandleMessage(WebView2 source, string json)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch { return; }

        using (doc)
        {
            var root = doc.RootElement;
            if (!root.TryGetProperty("kind", out var kindEl)) return;
            var kind = kindEl.GetString();

            if (kind == "event")
            {
                HandleEvent(root);
                return;
            }

            if (kind == "request")
            {
                var id = root.GetProperty("id").GetString()!;
                var action = root.GetProperty("action").GetString()!;
                var payload = root.TryGetProperty("payload", out var p) ? p.Clone() : default;
                try
                {
                    var result = await HandleRequest(action, payload);
                    RespondOk(source, id, result);
                }
                catch (Exception ex)
                {
                    RespondError(source, id, ex.Message);
                }
            }
        }
    }

    private void HandleEvent(JsonElement root)
    {
        var evt = root.GetProperty("event").GetString();
        var hasData = root.TryGetProperty("data", out var dataEl) && dataEl.ValueKind != JsonValueKind.Null;

        switch (evt)
        {
            case "control":
                if (hasData)
                {
                    var incoming = ToDict(dataEl);
                    ApplyPlayStartEffects(incoming);
                    var changed = _state.ApplyControl(incoming);
                    BroadcastEvent("state_update", changed);
                    // Picking an existing document from the list goes
                    // through here (a plain control push), not through
                    // ApplyTextAndActiveDoc — still worth remembering.
                    if (changed.TryGetValue("activeDocId", out var idEl) && idEl.ValueKind == JsonValueKind.String)
                    {
                        var id = idEl.GetString();
                        if (!string.IsNullOrEmpty(id)) SaveLastActiveDoc(id);
                    }
                    // Cue markers depend on the text, Start/Stop on playing —
                    // both need every key redrawn. Speed−/Speed+ only need
                    // their own readout key updated (see RedrawSpeedKey) —
                    // including right after startup, when the controller
                    // pushes its localStorage-restored speed/etc. through
                    // this same "control" event rather than through
                    // SetSpeed().
                    if (changed.ContainsKey("text") || changed.ContainsKey("playing"))
                        RefreshStreamDeckKeys();
                    else if (changed.ContainsKey("speed"))
                        RedrawSpeedKey();
                }
                break;

            case "reset":
                ClearScrollEnded();
                BroadcastEvent("reset", new Dictionary<string, JsonElement>());
                break;

            case "jump_cue":
                // Routed through JumpToCueByLabel (not a direct broadcast)
                // so a cue pill clicked straight in the controller also
                // updates _currentCueIndex — otherwise ShuttleXpress/Stream
                // Deck prev/next would only ever track jumps that went
                // through them, not ones triggered from the browser UI.
                if (hasData && dataEl.TryGetProperty("label", out var labelEl) && labelEl.ValueKind == JsonValueKind.String)
                {
                    var label = labelEl.GetString();
                    if (!string.IsNullOrEmpty(label)) JumpToCueByLabel(label);
                }
                break;

            // Manual "page through the text" nudge (controller's ↑/↓ keys) —
            // a plain relay like reset/jump_cue: the actual scroll position
            // only ever lives client-side in display.js, never in
            // PrompterState, so there's nothing here to track or persist.
            case "nudge_scroll":
                if (hasData) BroadcastEvent("nudge_scroll", ToDict(dataEl));
                break;

            // Where the controller page's preview box is (see
            // reportPreviewRect in controller.js) — the native preview
            // window follows it. (Frame stats now come from the render
            // thread, see PostNativeFrameStats.)
            case "preview_rect":
                if (hasData) HandlePreviewRect(dataEl);
                break;

            // Reading time under the text box (controller.js updateReadTime).
            case "estimate_text":
                if (hasData && dataEl.ValueKind == JsonValueKind.Object
                    && dataEl.TryGetProperty("text", out var estText) && estText.ValueKind == JsonValueKind.String)
                    PostReadEstimate(estText.GetString() ?? "");
                break;
        }
    }

    /// <summary>If <paramref name="payload"/> is turning playback on, also
    /// clears "scrollEnded" in the same payload — starting again always
    /// means the presenter has moved past whatever finished a moment ago.
    /// Mutates in place so it merges into a single state_update broadcast
    /// rather than firing a second one.</summary>
    /// <summary>If <paramref name="payload"/> is turning playback on, also
    /// clears "scrollEnded" (starting again always means the presenter has
    /// moved past whatever finished a moment ago) and — only when the
    /// operator's "blankAutoOff" preference is on — clears "blanked" too,
    /// so resuming playback automatically un-blanks the presentation
    /// screen instead of leaving it black. Mutates in place so both merge
    /// into a single state_update broadcast.</summary>
    private void ApplyPlayStartEffects(Dictionary<string, JsonElement> payload)
    {
        if (!payload.TryGetValue("playing", out var p) || p.ValueKind != JsonValueKind.True) return;

        payload["scrollEnded"] = JsonSerializer.SerializeToElement(false, JsonOpts.Default);

        var snapshot = _state.Snapshot();
        var autoOff = snapshot.TryGetValue("blankAutoOff", out var a) && a.ValueKind == JsonValueKind.True;
        if (autoOff) payload["blanked"] = JsonSerializer.SerializeToElement(false, JsonOpts.Default);
    }

    private void ClearScrollEnded()
    {
        var changed = _state.ApplyControl(new Dictionary<string, JsonElement>
        {
            ["scrollEnded"] = JsonSerializer.SerializeToElement(false, JsonOpts.Default),
        });
        BroadcastEvent("state_update", changed);
    }

    private static Dictionary<string, JsonElement> ToDict(JsonElement obj)
    {
        var dict = new Dictionary<string, JsonElement>();
        if (obj.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in obj.EnumerateObject())
                dict[prop.Name] = prop.Value.Clone();
        }
        return dict;
    }

    private async Task<object?> HandleRequest(string action, JsonElement payload)
    {
        switch (action)
        {
            case "listDocuments":
                return _docs.List();

            case "getDocument":
                return _docs.Get(payload.GetProperty("id").GetString()!);

            case "createDocument":
            {
                var name = payload.TryGetProperty("name", out var n) ? n.GetString() ?? "Unbenannt" : "Unbenannt";
                var text = payload.GetProperty("text").GetString() ?? "";
                var doc = _docs.Create(name, text);
                ApplyTextAndActiveDoc(text, doc.Id);
                BroadcastEvent("documents_update", new Dictionary<string, JsonElement>());
                return doc;
            }

            case "saveDocument":
            {
                var id = payload.GetProperty("id").GetString()!;
                var text = payload.GetProperty("text").GetString() ?? "";
                var name = payload.TryGetProperty("name", out var n) ? n.GetString() : null;
                DocumentRecord? doc;
                if (_docs.Get(id) is { Locked: true } original)
                {
                    // The text must reach the prompter in any case, but a
                    // locked document stays as it is: changes go into a copy.
                    var renamed = !string.IsNullOrWhiteSpace(name) && name != original.Name;
                    var suffix = payload.TryGetProperty("copySuffix", out var cs) ? cs.GetString() : null;
                    doc = !renamed && text == original.Text
                        ? original
                        : _docs.Create(renamed ? name! : CopyName(original.Name, suffix ?? "Kopie"), text);
                }
                else doc = _docs.SaveText(id, text, name);
                if (doc == null) throw new InvalidOperationException("Dokument nicht gefunden.");
                ApplyTextAndActiveDoc(text, doc.Id);
                BroadcastEvent("documents_update", new Dictionary<string, JsonElement>());
                return doc;
            }

            case "lockDocument":
            {
                _docs.SetLocked(payload.GetProperty("id").GetString()!, payload.GetProperty("locked").GetBoolean());
                BroadcastEvent("documents_update", new Dictionary<string, JsonElement>());
                return new { ok = true };
            }

            case "deleteDocument":
            {
                var id = payload.GetProperty("id").GetString()!;
                _docs.Delete(id);
                BroadcastEvent("documents_update", new Dictionary<string, JsonElement>());
                return new { ok = true };
            }

            case "uploadFile":
                return await UploadFileAsync();

            case "saveAsWord":
            {
                var text = payload.GetProperty("text").GetString() ?? "";
                var suggestedName = payload.TryGetProperty("name", out var sn) ? sn.GetString() ?? "" : "";
                return await SaveAsWordAsync(text, suggestedName);
            }

            case "getDisplayBounds":
            {
                var b = DisplayForm?.CurrentBounds;
                return new { w = b?.Width ?? 1280, h = b?.Height ?? 720 };
            }

            case "getSnapshot":
                // Used by the controller to re-sync its embedded preview
                // iframe, which WebView2 doesn't auto-forward messages
                // into (see bridge.js).
                return _state.Snapshot();

            case "showDisplay":
                DisplayForm?.ShowOnSecondScreen();
                return new { ok = true };

            case "showResolution":
            {
                var title = payload.TryGetProperty("title", out var ti) ? ti.GetString() ?? "" : "";
                var body = payload.TryGetProperty("body", out var bo) ? bo.GetString() ?? "" : "";
                var lang = payload.TryGetProperty("lang", out var la) ? la.GetString() ?? "de" : "de";

                // Asked again by the window whenever the monitors change.
                Forms.ResolutionForm.Monitor Find()
                {
                    var deviceName = DisplayModeInfo.GetSecondMonitorDeviceName();
                    if (deviceName == null) return new(null, "", []);
                    var friendlyName = DisplayModeInfo.GetFriendlyName(deviceName);
                    var modesHeader = (lang == "en", friendlyName) switch
                    {
                        (true, not null) => $"Detected 2nd monitor \"{friendlyName}\" — pick a resolution and click Test:",
                        (true, null) => "Detected 2nd monitor — pick a resolution and click Test:",
                        (false, not null) => $"Erkannter 2. Bildschirm \"{friendlyName}\" — Auflösung wählen und auf \"Testen\" klicken:",
                        (false, null) => "Erkannter 2. Bildschirm — Auflösung wählen und auf \"Testen\" klicken:",
                    };

                    return new(deviceName, modesHeader, DisplayModeInfo.GetPreciseModes(deviceName));
                }

                ControllerForm?.ShowResolution(title, body, lang, Find);
                return new { ok = true };
            }

            // Floating windows (docs, look, screen, net, remote, help): the
            // page fills them, the host only shows and hides them.
            case "showWindow":
                ControllerForm?.ShowFloating(payload.GetProperty("key").GetString()!,
                    payload.GetProperty("w").GetInt32(), payload.GetProperty("h").GetInt32(),
                    payload.TryGetProperty("resizable", out var rs) && rs.ValueKind == JsonValueKind.True);
                return new { ok = true };

            case "hideWindow":
                ControllerForm?.HideFloating(payload.GetProperty("key").GetString()!);
                return new { ok = true };

            case "windowTitles":
                ControllerForm?.SetFloatingTitles(payload.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString() ?? ""));
                return new { ok = true };

            case "fileMenu":
                return ControllerForm == null ? null : await ControllerForm.ShowFileMenu(
                    payload.GetProperty("x").GetDouble(), payload.GetProperty("y").GetDouble(), payload.GetProperty("dpr").GetDouble(),
                    payload.GetProperty("items").EnumerateArray().Select(i => (i.GetProperty("id").GetString()!, i.GetProperty("label").GetString()!)).ToList());

            case "message":
                return ControllerForm == null ? false : await ControllerForm.ShowMessage(
                    payload.GetProperty("text").GetString() ?? "", payload.GetProperty("ok").GetString() ?? "OK",
                    payload.TryGetProperty("cancel", out var c) ? c.GetString() : null);

            case "insertMarker":
                return ControllerForm == null ? null : await ControllerForm.ShowMarkerForm(
                    payload.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString() ?? ""));

            case "closeFileMenu":
                ControllerForm?.CloseFileMenu();
                return new { ok = true };

            case "getApiInfo":
                return new { port = _api.Port, addresses = _api.Addresses, running = _api.IsRunning, error = _api.LastError };

            case "setApiEnabled":
            {
                _apiEnabledIntent = payload.GetProperty("enabled").GetBoolean();
                if (_apiEnabledIntent) _api.Start(); else _api.Stop();
                SaveApiPreferences(_apiEnabledIntent, _api.Port);
                return new { port = _api.Port, addresses = _api.Addresses, running = _api.IsRunning, error = _api.LastError };
            }

            case "setApiPort":
            {
                var port = payload.GetProperty("port").GetInt32();
                if (port < 1 || port > 65535) throw new InvalidOperationException("Port muss zwischen 1 und 65535 liegen.");
                _api.SetPort(port);
                SaveApiPreferences(_apiEnabledIntent, port);
                return new { port = _api.Port, addresses = _api.Addresses, running = _api.IsRunning, error = _api.LastError };
            }

            case "getNetOutput":
                return NetOutputInfo();

            case "setNetOutput":
                return SetNetOutput(payload);

            case "getAppInfo":
                return new { version = AppInfo.Version, company = AppInfo.Company };

            // The page says which language it shows; the update window follows.
            case "language":
                _updater.SetLanguage(payload.GetProperty("lang").GetString() == "en" ? "en" : "de");
                return new { ok = true };

            case "showUpdate":
                _updater.Show();
                return new { ok = true };

            default:
                throw new InvalidOperationException("Unbekannte Aktion: " + action);
        }
    }

    /// <summary>"Rede.docx" -> "Rede (Kopie).docx"</summary>
    private static string CopyName(string name, string suffix)
    {
        var ext = Path.GetExtension(name).ToLowerInvariant() is ".docx" or ".txt" ? Path.GetExtension(name) : "";
        return $"{name[..^ext.Length]} ({suffix}){ext}";
    }

    private void ApplyTextAndActiveDoc(string text, string activeDocId)
    {
        var payload = new Dictionary<string, JsonElement>
        {
            ["text"] = JsonSerializer.SerializeToElement(text, JsonOpts.Default),
            ["activeDocId"] = JsonSerializer.SerializeToElement(activeDocId, JsonOpts.Default),
        };
        var changed = _state.ApplyControl(payload);
        BroadcastEvent("state_update", changed);
        SaveLastActiveDoc(activeDocId);
        RefreshStreamDeckKeys();
    }

    private Task<object?> UploadFileAsync()
    {
        var tcs = new TaskCompletionSource<object?>();
        var owner = ControllerForm;
        if (owner == null) { tcs.SetResult(null); return tcs.Task; }

        owner.Invoke(() =>
        {
            using var ofd = new System.Windows.Forms.OpenFileDialog
            {
                Filter = "Word- oder Textdokument (*.docx;*.txt)|*.docx;*.txt",
                CheckFileExists = true,
            };
            if (ofd.ShowDialog(owner) != System.Windows.Forms.DialogResult.OK)
            {
                tcs.SetResult(null);
                return;
            }

            try
            {
                var path = ofd.FileName;
                var text = path.EndsWith(".docx", StringComparison.OrdinalIgnoreCase)
                    ? WordImporter.ExtractText(path)
                    : File.ReadAllText(path);
                var doc = _docs.Create(Path.GetFileName(path), text);
                ApplyTextAndActiveDoc(text, doc.Id);
                BroadcastEvent("documents_update", new Dictionary<string, JsonElement>());
                tcs.SetResult(doc);
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        });

        return tcs.Task;
    }

    /// <summary>Exports the current editor text to a new .docx file the
    /// operator picks — one paragraph per line, no formatting (see
    /// WordExporter). Purely a file-system export: it doesn't touch
    /// DocumentStore/the document list, since the operator is choosing an
    /// external location, not saving into this app's own document
    /// library.</summary>
    private Task<object?> SaveAsWordAsync(string text, string suggestedName)
    {
        var tcs = new TaskCompletionSource<object?>();
        var owner = ControllerForm;
        if (owner == null) { tcs.SetResult(null); return tcs.Task; }

        owner.Invoke(() =>
        {
            using var sfd = new System.Windows.Forms.SaveFileDialog
            {
                Filter = "Word-Dokument (*.docx)|*.docx",
                DefaultExt = "docx",
                AddExtension = true,
                FileName = string.IsNullOrWhiteSpace(suggestedName) ? "Teleprompter-Text.docx" : suggestedName,
            };
            if (sfd.ShowDialog(owner) != System.Windows.Forms.DialogResult.OK)
            {
                tcs.SetResult(null);
                return;
            }

            try
            {
                WordExporter.Save(sfd.FileName, text);
                tcs.SetResult(new { ok = true, path = sfd.FileName });
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        });

        return tcs.Task;
    }

    private double _outputHz;
    private DateTime _outputHzAt = DateTime.MinValue;

    private double CachedOutputHz()
    {
        if (DateTime.UtcNow - _outputHzAt < TimeSpan.FromSeconds(10)) return _outputHz;
        _outputHzAt = DateTime.UtcNow;
        try
        {
            var dev = DisplayModeInfo.GetSecondMonitorDeviceName();
            _outputHz = dev == null ? 0 : DisplayModeInfo.GetCurrentMode(dev)?.Hz ?? 0;
        }
        catch
        {
            _outputHz = 0;
        }
        return _outputHz;
    }

    private void BroadcastEvent(string evt, object? data)
    {
        PostEvent(_controllerView, evt, data);
        ForwardToNative(evt, data);
    }

    private static void PostEvent(WebView2? view, string evt, object? data)
    {
        if (view?.CoreWebView2 == null) return;
        var msg = new { kind = "event", @event = evt, data };
        view.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(msg, JsonOpts.Default));
    }

    private static void RespondOk(WebView2 view, string id, object? data)
    {
        if (view.CoreWebView2 == null) return;
        var msg = new { kind = "response", id, ok = true, data };
        view.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(msg, JsonOpts.Default));
    }

    private static void RespondError(WebView2 view, string id, string error)
    {
        if (view.CoreWebView2 == null) return;
        var msg = new { kind = "response", id, ok = false, error };
        view.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(msg, JsonOpts.Default));
    }

    // ---- Stream Deck ----
    //
    // Same cue-marker syntax the display/controller already parse
    // ("***label***" / "***order|name***") — bookmarks fill every key
    // except the bottom row, which is reserved for five fixed transport
    // slots, left to right: TOP (jump back to the beginning), a
    // display-only current-speed readout, Start/Stop, Speed−, Speed+ —
    // matching a 15-key Stream Deck's physical keys 11-15. Everything is
    // regenerated from scratch whenever
    // the text or the playing state changes, so it never needs the JS side
    // to tell it when a cue got typed or removed.
    private static readonly Regex CueRegex = new(@"\*\*\*(.+?)\*\*\*", RegexOptions.Compiled);
    private const int TransportKeyCount = 5;
    private static readonly Color StartColor = Color.FromArgb(0, 150, 0);   // always green, regardless of state
    private static readonly Color StopColor = Color.FromArgb(190, 0, 0);    // always red
    private static readonly Color ConfirmColor = Color.White;               // brief "command received" flash
    private static readonly TimeSpan ConfirmDuration = TimeSpan.FromSeconds(2);

    private record CueMarker(string Label, string DisplayText);

    private static List<CueMarker> ParseCues(string text)
    {
        var cues = new List<CueMarker>();
        foreach (Match m in CueRegex.Matches(text))
        {
            var raw = m.Groups[1].Value;
            var pipeIdx = raw.IndexOf('|');
            var display = pipeIdx >= 0
                ? raw[..pipeIdx] + "\n" + raw[(pipeIdx + 1)..]
                : raw;
            cues.Add(new CueMarker(raw, display));
        }
        return cues;
    }

    private string CurrentText()
    {
        var snapshot = _state.Snapshot();
        return snapshot.TryGetValue("text", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() ?? "" : "";
    }

    private List<CueMarker> CurrentCues() => ParseCues(CurrentText());

    /// <summary>What a key should currently show — label text, plus
    /// background/foreground colors for the fixed-meaning transport keys
    /// (both null for cue keys, which just get the default black-on-white).
    /// Centralized so a full redraw and a single post-press redraw never
    /// disagree. Branches on the connected device's actual key count/grid —
    /// counted fresh every time, so whatever's plugged in when the deck
    /// connects gets a layout that actually fits it: the 15-key original
    /// (5x3), the 32-key XL (8x4), and the 6-key Mini (3x2) each need a
    /// meaningfully different arrangement, not just a truncated version of
    /// the same one.</summary>
    private (string Label, Color? Bg, Color? Fg) GetKeyVisual(int index)
    {
        static (string, Color?, Color?) Blank() => ("", null, null);

        if (!_deck.IsConnected) return Blank();
        var count = _deck.KeyCount;
        var countX = _deck.CountX;
        if (count == 0 || countX == 0 || index < 0 || index >= count) return Blank();

        var snapshot = _state.Snapshot();
        var playing = snapshot.TryGetValue("playing", out var p) && p.ValueKind == JsonValueKind.True;
        var speed = snapshot.TryGetValue("speed", out var s) && s.ValueKind == JsonValueKind.Number ? s.GetInt32() : 150;
        // The label always names the ACTION the key performs next, and is
        // colored for that action — "Start" (not playing yet) is always
        // green, "Stop" (already playing) always red, regardless of which
        // one was showing a moment ago.
        var startStopBg = playing ? StopColor : StartColor;
        (string, Color?, Color?) Top() => ("TOP", null, null);
        (string, Color?, Color?) SpeedReadout() => ($"Speed\n{speed}", null, null); // display-only
        (string, Color?, Color?) StartStop() => (playing ? "Stop" : "Start", startStopBg, Color.White);
        (string, Color?, Color?) Minus() => ("−", null, null);
        (string, Color?, Color?) Plus() => ("+", null, null);

        // Mini (3x2): no room left for bookmarks once the five transport
        // roles are placed, so it doesn't get any — split across both rows
        // instead of a dedicated bottom row, since no single row here is
        // wide enough for all five.
        if (count == 6 && countX == 3)
        {
            return index switch
            {
                0 => Top(),
                1 => SpeedReadout(),
                3 => StartStop(),
                4 => Minus(),
                5 => Plus(),
                _ => Blank(), // index 2: unused third slot of the top row
            };
        }

        var transportStart = count - countX;
        if (index >= transportStart)
        {
            var offset = index - transportStart;
            var transportKeys = Math.Min(TransportKeyCount, countX);
            if (offset >= transportKeys) return Blank();
            return offset switch
            {
                0 => Top(),
                1 => SpeedReadout(),
                2 => StartStop(),
                3 => Minus(),
                4 => Plus(),
                _ => Blank(),
            };
        }

        var cues = CurrentCues();

        // Original (5x3): only 10 keys are left for bookmarks, so reserve
        // the last of those as a "there are more" indicator instead of
        // silently dropping markers past the 9th. The XL's 24 has never
        // run into that in practice, so it just uses all of them directly.
        if (count == 15 && countX == 5)
        {
            const int maxCueSlots = 9;
            if (index < maxCueSlots)
                return index < cues.Count ? (cues[index].DisplayText, null, null) : Blank();
            return index == maxCueSlots && cues.Count > maxCueSlots ? ("...", null, null) : Blank();
        }

        return index < cues.Count ? (cues[index].DisplayText, null, null) : Blank();
    }

    private void RedrawKey(int index)
    {
        var (label, bg, fg) = GetKeyVisual(index);
        _deck.SetKey(index, label, bg, fg);
    }

    private void RefreshStreamDeckKeys()
    {
        if (!_deck.IsConnected) return;
        for (var i = 0; i < _deck.KeyCount; i++) RedrawKey(i);
    }

    /// <summary>Redraws only the display-only "Speed" readout key instead of
    /// the whole deck — the controller's speed slider fires a control event
    /// on every pixel of drag with no throttling, and a full
    /// RefreshStreamDeckKeys() (every key, redrawn and re-sent over USB) on
    /// each of those would visibly stutter, especially on the 32-key XL.
    /// Mirrors the same per-layout key-index logic as GetKeyVisual's
    /// SpeedReadout() placement.</summary>
    private void RedrawSpeedKey()
    {
        if (!_deck.IsConnected) return;
        var count = _deck.KeyCount;
        var countX = _deck.CountX;

        if (count == 6 && countX == 3)
        {
            RedrawKey(1);
            return;
        }

        var transportStart = count - countX;
        var transportKeys = Math.Min(TransportKeyCount, countX);
        if (transportKeys > 1) RedrawKey(transportStart + 1);
    }

    // Flashes the just-pressed key white for two seconds — confirmation
    // that the command actually reached and was applied by AppHub, not
    // just that the physical key registered a press. Called only after the
    // action already ran, so the label/color it reverts back to reflects
    // the new state (e.g. Start having just flipped to Stop).
    private void ConfirmKeyPress(int index)
    {
        if (!_deck.IsConnected) return;
        var (label, _, _) = GetKeyVisual(index);
        _deck.SetKey(index, label, ConfirmColor, Color.Black);
        Task.Run(async () =>
        {
            await Task.Delay(ConfirmDuration);
            // Back on the UI thread like every other call into AppHub state —
            // and guarded, since the device may have been unplugged during
            // the delay (RedrawKey/SetKey would otherwise throw unobserved
            // on this background task).
            try
            {
                InvokeOnUiThread(() => RedrawKey(index));
            }
            catch
            {
                // Best effort — a missed confirm-flash revert isn't worth surfacing.
            }
        });
    }

    private void OnStreamDeckKeyPressed(int index)
    {
        // KeyStateChanged fires on the device's own background thread, and
        // everything else in AppHub (WebView2 calls, PostWebMessageAsJson)
        // must run on the UI thread the forms were created on.
        var owner = ControllerForm;
        if (owner == null || owner.IsDisposed) return;
        if (owner.InvokeRequired) { owner.Invoke(() => HandleStreamDeckKey(index)); return; }
        HandleStreamDeckKey(index);
    }

    private void HandleStreamDeckKey(int index)
    {
        if (!_deck.IsConnected) return;
        var count = _deck.KeyCount;
        var countX = _deck.CountX;
        var handled = false;
        // Start/Stop already gives its own feedback by flipping color/label
        // on press — the white confirm flash would just be redundant there.
        var needsConfirmFlash = true;

        if (count == 6 && countX == 3)
        {
            switch (index)
            {
                case 0: JumpToStart(); handled = true; break;
                // index 1 is the Speed display-only key, 2 is unused — no action.
                case 3: TogglePlaying(); handled = true; needsConfirmFlash = false; break;
                case 4: AdjustSpeed(-10); handled = true; break;
                case 5: AdjustSpeed(10); handled = true; break;
            }
            if (handled && needsConfirmFlash) ConfirmKeyPress(index);
            return;
        }

        var transportKeys = Math.Min(TransportKeyCount, countX);
        var transportStart = count - countX;

        if (index >= transportStart)
        {
            switch (index - transportStart)
            {
                case 0 when transportKeys > 0: JumpToStart(); handled = true; break;
                // offset 1 is the Speed display-only key — no action.
                case 2 when transportKeys > 2: TogglePlaying(); handled = true; needsConfirmFlash = false; break;
                case 3 when transportKeys > 3: AdjustSpeed(-10); handled = true; break;
                case 4 when transportKeys > 4: AdjustSpeed(10); handled = true; break;
            }
        }
        else if (count == 15 && countX == 5)
        {
            // The last of the 10 non-transport keys is the "..." overflow
            // indicator (see GetKeyVisual) — not a real marker, no action.
            if (index < 9) handled = JumpToCueByIndex(index);
        }
        else
        {
            handled = JumpToCueByIndex(index);
        }

        if (handled && needsConfirmFlash) ConfirmKeyPress(index);
    }

    // ---- Contour ShuttleXpress ----
    //
    // Standard shuttle/jog split: the spring-loaded ring is "shuttle" (its
    // deflection sets play speed and direction, snapping back to center
    // stops it — the same convention as any NLE's JKL shuttle), the wheel
    // is "jog" (each detent nudges something by a small fixed step). This
    // teleprompter has no reverse-scroll, so ring deflection in either
    // direction just drives forward speed — a reasonable default, easily
    // changed later if that turns out to feel wrong on the real hardware.
    private const int ShuttleRingSpeedStep = 1;  // px/s per tick and ring position (position 1 = +10 px/s per second, 7 = +70)
    private const int ShuttleRingTickMs = 100;
    private const int ShuttleJogSpeedStep = 10;  // same step size as Stream Deck/HTTP AdjustSpeed

    // Fixed mapping for the 5 buttons (Peter's own layout, physical
    // buttons 1-5 left to right — index is 0-based): 1/2 step through cue
    // markers, 3 restarts, 5 is Start/Stop. Button 4 is deliberately
    // unmapped — speed is already covered by the ring/jog wheel, no need
    // for it on a button too.
    private void HandleShuttleButton(int index)
    {
        switch (index)
        {
            case 0: JumpToPrevCue(); break;
            case 1: JumpToNextCue(); break;
            case 2: JumpToStart(); break;
            case 4: TogglePlaying(); break;
        }
    }

    // Outer ring (Peter 2026-12-06): controls how fast the speed CHANGES.
    // Held at position n to the right, the speed rises by n px/s every tick
    // (100 ms) until let go; to the left it falls the same way. Letting go
    // (centre) stops the change and keeps the speed. The ring no longer
    // starts or stops the prompter.
    private int _shuttleRing;
    private System.Windows.Forms.Timer? _shuttleRingTimer;

    private void HandleShuttleRing(int ring)
    {
        _shuttleRing = ring;
        if (ring == 0) { _shuttleRingTimer?.Stop(); return; }

        if (_shuttleRingTimer == null)
        {
            _shuttleRingTimer = new System.Windows.Forms.Timer { Interval = ShuttleRingTickMs };
            _shuttleRingTimer.Tick += (_, _) =>
            {
                if (_shuttleRing == 0) { _shuttleRingTimer.Stop(); return; }
                AdjustSpeed(_shuttleRing * ShuttleRingSpeedStep);
            };
        }
        if (!_shuttleRingTimer.Enabled)
        {
            AdjustSpeed(ring * ShuttleRingSpeedStep); // react at once, then every tick
            _shuttleRingTimer.Start();
        }
    }

    // All three ShuttleXpressService events fire on its own background
    // read thread — same UI-thread marshaling requirement as the Stream
    // Deck's KeyStateChanged (see OnStreamDeckKeyPressed).
    private void OnShuttleRingChanged(int ring)
    {
        var owner = ControllerForm;
        if (owner == null || owner.IsDisposed) return;
        if (owner.InvokeRequired) { owner.Invoke(() => HandleShuttleRing(ring)); return; }
        HandleShuttleRing(ring);
    }

    private void OnShuttleJogTurned(int delta)
    {
        var owner = ControllerForm;
        if (owner == null || owner.IsDisposed) return;
        if (owner.InvokeRequired) { owner.Invoke(() => AdjustSpeed(delta * ShuttleJogSpeedStep)); return; }
        AdjustSpeed(delta * ShuttleJogSpeedStep);
    }

    private void OnShuttleButtonPressed(int index)
    {
        var owner = ControllerForm;
        if (owner == null || owner.IsDisposed) return;
        if (owner.InvokeRequired) { owner.Invoke(() => HandleShuttleButton(index)); return; }
        HandleShuttleButton(index);
    }

    // ---- Remote control surface ----
    //
    // Shared by the Stream Deck key handler above and HttpApiService below —
    // whichever remote control scheme is asking (a physical key or an HTTP
    // GET from Companion or anything else), it all funnels through here.

    public Dictionary<string, JsonElement> Snapshot() => _state.Snapshot();

    public void SetSpeed(int value)
    {
        var next = Math.Clamp(value, 10, 500);
        var changed = _state.ApplyControl(new Dictionary<string, JsonElement>
        {
            ["speed"] = JsonSerializer.SerializeToElement(next, JsonOpts.Default),
        });
        BroadcastEvent("state_update", changed);
        RedrawSpeedKey(); // only the readout key needs updating, not the whole deck
    }

    public void AdjustSpeed(int delta)
    {
        var snapshot = _state.Snapshot();
        var current = snapshot.TryGetValue("speed", out var s) && s.ValueKind == JsonValueKind.Number ? s.GetInt32() : 150;
        SetSpeed(current + delta);
    }

    public void SetPlaying(bool playing)
    {
        var payload = new Dictionary<string, JsonElement>
        {
            ["playing"] = JsonSerializer.SerializeToElement(playing, JsonOpts.Default),
        };
        ApplyPlayStartEffects(payload);
        var changed = _state.ApplyControl(payload);
        BroadcastEvent("state_update", changed);
        RefreshStreamDeckKeys();
    }

    public void Play() => SetPlaying(true);
    public void Stop() => SetPlaying(false);

    /// <summary>Hides the presenter's text behind full black on the real
    /// display (and the live preview) without stopping playback — for
    /// cutting away to a guest/other camera without losing scroll
    /// position. Callable from the controller UI or the HTTP API.</summary>
    public void SetBlanked(bool blanked)
    {
        var changed = _state.ApplyControl(new Dictionary<string, JsonElement>
        {
            ["blanked"] = JsonSerializer.SerializeToElement(blanked, JsonOpts.Default),
        });
        BroadcastEvent("state_update", changed);
    }

    public void TogglePlaying()
    {
        var snapshot = _state.Snapshot();
        var playing = snapshot.TryGetValue("playing", out var p) && p.ValueKind == JsonValueKind.True;
        SetPlaying(!playing);
    }

    // Mirrors the controller's "Von vorne" button: stop, then reset the
    // scroll position back to the start (or the ready-start line).
    public void JumpToStart()
    {
        SetPlaying(false);
        ClearScrollEnded();
        BroadcastEvent("reset", new Dictionary<string, JsonElement>());
    }

    // Tracks the index of the last cue actually jumped to, regardless of
    // where the jump came from (controller pill, Stream Deck, HTTP API, or
    // ShuttleXpress) — what JumpToPrevCue/JumpToNextCue below step
    // relative to. -1 means "no cue jumped to yet" (or the label wasn't
    // found in the current text, e.g. after the text changed).
    private int _currentCueIndex = -1;

    public void JumpToCueByLabel(string label)
    {
        _currentCueIndex = CurrentCues().FindIndex(c => c.Label == label);
        BroadcastEvent("jump_cue", new Dictionary<string, JsonElement>
        {
            ["label"] = JsonSerializer.SerializeToElement(label, JsonOpts.Default),
        });
    }

    /// <returns>False if there's no cue at that position (e.g. index out of range).</returns>
    public bool JumpToCueByIndex(int index)
    {
        var cues = CurrentCues();
        if (index < 0 || index >= cues.Count) return false;
        JumpToCueByLabel(cues[index].Label);
        return true;
    }

    public void JumpToPrevCue()
    {
        var cues = CurrentCues();
        if (cues.Count == 0) return;
        var idx = _currentCueIndex <= 0 ? 0 : _currentCueIndex - 1;
        JumpToCueByLabel(cues[idx].Label);
    }

    public void JumpToNextCue()
    {
        var cues = CurrentCues();
        if (cues.Count == 0) return;
        var idx = _currentCueIndex < 0 ? 0 : Math.Min(_currentCueIndex + 1, cues.Count - 1);
        JumpToCueByLabel(cues[idx].Label);
    }
}
