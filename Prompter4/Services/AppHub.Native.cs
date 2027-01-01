using System.Text.Json;
using Teleprompter.Forms;
using Teleprompter.Native;

namespace Teleprompter.Services;

/// <summary>
/// Glue between the hub and the native prompter output. Replaces what the
/// WebView2 display page used to do with the same messages:
///   state_update → new SceneSettings (+ playing/speed when they changed),
///   reset / jump_cue / nudge_scroll → the matching NativeOutput command,
///   end of text → "playing:false, scrollEnded:true", as display.js sent it,
///   every 2 s → "frame_stats" for the Hz readout in the controller,
///   4× a second → "progress" for the bar under the preview.
/// </summary>
public partial class AppHub
{
    private System.Windows.Forms.Timer? _nativeStatsTimer;
    private long _lastTotalRepeated;
    private System.Windows.Forms.Timer? _progressTimer;

    /// <summary>Call on the UI thread once the output window is shown (its
    /// NativeOutput exists from handle creation on).</summary>
    public void AttachNativeOutput(NativeOutputForm form)
    {
        DisplayForm = form;
        form.ScreenChanged += NotifyDisplayBoundsChanged;
        var output = form.Output;
        if (output == null) return;

        // Raised on the render thread: never block it — BeginInvoke, not Invoke.
        output.ScrollEnded += () =>
        {
            var owner = ControllerForm;
            if (owner != null && owner.IsHandleCreated && !owner.IsDisposed) owner.BeginInvoke(OnNativeScrollEnded);
        };

        PushSceneToNative();
        output.Speed = SnapshotNumber(_state.Snapshot(), "speed", 150);

        _nativeStatsTimer = new System.Windows.Forms.Timer { Interval = 2000 };
        _nativeStatsTimer.Tick += (_, _) => PostNativeFrameStats();
        _nativeStatsTimer.Start();

        StartNetOutput();

        _progressTimer ??= new System.Windows.Forms.Timer { Interval = 250 };
        _progressTimer.Tick -= OnProgressTick;
        _progressTimer.Tick += OnProgressTick;
        _progressTimer.Start();
    }

    // ---- reading progress / remaining time (Weg 1, 2026-12-07) ----
    //
    // The script is weighed in speech units (≈ syllables + pauses, see
    // SpeechWeight). While the prompter runs, the units it moves through per
    // second ARE the speaker's rate - the operator follows the speaker - so
    // remaining = units still below the reading line / rate. Sample = speed ×
    // density over about one screen around the reading line (NativeOutput),
    // smoothed over ~10 s of playing time, kept across stops and texts (same
    // speaker, usually); before any playback the nominal rate.
    // First version measured units passed per 0.25 s instead: an empty line
    // vs. a full one made the samples jump so much that the fast-forward
    // limit threw away the dense ones and kept the empty ones (test
    // 2026-12-07: "3.5 gemessen" at a real 19 units/s).

    private const double RateSmoothingSec = 10;
    private const double RateMeasuredAfterSec = 5;
    private const double RateIgnoreAbove = 10; // ~2× normal speaking: above that the operator is skimming, not following a speaker
    private double _progLastSec;
    private double _speakerRate = double.NaN, _rateMeasuredSec;
    private string _lastProgressKey = "";

    /// <summary>Reading time of the text box's script per language, in units
    /// already scaled to seconds × rate; the page divides by the bar's rate.</summary>
    private void PostReadEstimate(string text)
    {
        var parts = SpeechWeight.EstimateScript(text);
        PostEvent(_controllerView, "read_estimate", new
        {
            nominalRate = SpeechWeight.NominalRate,
            parts = parts.Select(p => new { lang = LanguageDetector.Code(p.Lang), units = Math.Round(p.Units, 1) }).ToArray(),
        });
    }

    private void OnProgressTick(object? sender, EventArgs e)
    {
        var p = DisplayForm?.Output?.Progress;
        if (p == null) return;

        var dT = p.PlaySec - _progLastSec;
        _progLastSec = p.PlaySec;
        // dT < 0: new output (counter restarted) - just take the new base.
        if (dT > 0.05 && dT < 2 && p.Playing && !double.IsNaN(p.Rate))
        {
            var inst = p.Rate;
            if (inst is > 0.3 and <= RateIgnoreAbove)
            {
                if (double.IsNaN(_speakerRate)) _speakerRate = SpeechWeight.NominalRate;
                _speakerRate += (1 - Math.Exp(-dT / RateSmoothingSec)) * (inst - _speakerRate);
                _rateMeasuredSec += dT;
            }
        }

        var measured = _rateMeasuredSec >= RateMeasuredAfterSec;
        var rate = double.IsNaN(_speakerRate) ? SpeechWeight.NominalRate : Math.Max(0.5, _speakerRate);
        var left = Math.Max(0, p.Total - p.Done);
        var remaining = p.Total > 0 ? (int)Math.Ceiling(left / rate) : 0;
        var pct = p.Total > 0 ? Math.Clamp(p.Done / p.Total * 100, 0, 100) : 0;
        var atEnd = p.Total > 0 && left < 0.05;

        // Only post what the bar can show differently.
        var key = $"{pct:0.0}|{remaining}|{rate:0.0}|{measured}|{p.Playing}|{atEnd}|{p.Total > 0}|{p.Languages}";
        if (key == _lastProgressKey) return;
        _lastProgressKey = key;
        PostEvent(_controllerView, "progress", new
        {
            hasText = p.Total > 0,
            pct = Math.Round(pct, 1),
            remainingSec = remaining,
            totalSec = (int)Math.Ceiling(p.Total / rate),
            rate = Math.Round(rate, 1),
            measured,
            playing = p.Playing,
            atEnd,
            languages = p.Languages,
        });
    }

    private void ForwardToNative(string evt, object? data)
    {
        var output = DisplayForm?.Output;
        if (output == null) return;
        var dict = data as Dictionary<string, JsonElement>;

        switch (evt)
        {
            case "state_update":
                PushSceneToNative();
                if (dict != null)
                {
                    if (dict.TryGetValue("speed", out var sp) && sp.ValueKind == JsonValueKind.Number)
                        output.Speed = sp.GetDouble();
                    if (dict.TryGetValue("playing", out var pl) && pl.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    {
                        output.Playing = pl.GetBoolean();
                        ControllerForm?.SetPreviewScrollable(!output.Playing);
                    }
                }
                break;

            case "reset":
                output.Reset();
                break;

            case "jump_cue":
                if (dict != null && dict.TryGetValue("label", out var lb) && lb.ValueKind == JsonValueKind.String)
                    output.JumpToCue(lb.GetString()!);
                break;

            case "nudge_scroll":
                if (dict != null)
                {
                    var dir = dict.TryGetValue("direction", out var d) && d.ValueKind == JsonValueKind.Number && d.GetDouble() < 0 ? -1 : 1;
                    var page = dict.TryGetValue("unit", out var u) && u.ValueKind == JsonValueKind.String && u.GetString() == "page";
                    output.Nudge(dir, page);
                }
                break;
        }
    }

    private void PushSceneToNative()
    {
        var output = DisplayForm?.Output;
        if (output == null) return;
        var s = _state.Snapshot();
        output.SetScene(new SceneSettings
        {
            Text = SnapshotString(s, "text", ""),
            FontSize = (float)SnapshotNumber(s, "fontSize", 80),
            TextColor = SnapshotString(s, "textColor", "#ffffff"),
            TextWidthPct = (int)SnapshotNumber(s, "textWidthPct", 80),
            TextAlign = SnapshotString(s, "textAlign", "center"),
            FontFamily = SnapshotString(s, "fontFamily", "Arial"),
            Mirror = SnapshotBool(s, "mirror", false),
            Rotate = (int)SnapshotNumber(s, "rotate", 0),
            StartMode = SnapshotString(s, "startMode", "black"),
            ShowCuePill = SnapshotBool(s, "showCuePill", true),
            Blanked = SnapshotBool(s, "blanked", false),
        });
    }

    /// <summary>Mouse wheel over the native preview window. Standing still it
    /// scrolls the text (Peter 2026-12-31: to reach a place without a marker);
    /// one line per notch (three were too coarse), with Shift nearly a full screen. While running it
    /// is the speed: handed to the controller page, which treats it like a
    /// wheel over its own controls. deltaY with the browser's sign: positive =
    /// towards the user.</summary>
    public void OnPreviewWheel(int windowsDelta, bool shift)
    {
        var output = DisplayForm?.Output;
        if (output == null || output.Playing)
        {
            PostEvent(_controllerView, "preview_wheel", new { deltaY = -windowsDelta });
            return;
        }
        var notches = -windowsDelta / 120.0; // touchpads send fractions
        output.ScrollBy(shift ? 0 : notches, shift ? notches : 0);
        if (SnapshotBool(_state.Snapshot(), "scrollEnded", false)) ClearScrollEnded();
    }

    /// <summary>Same as display.js reaching the end: stop and say so.</summary>
    private void OnNativeScrollEnded()
    {
        var changed = _state.ApplyControl(new Dictionary<string, JsonElement>
        {
            ["playing"] = JsonSerializer.SerializeToElement(false, JsonOpts.Default),
            ["scrollEnded"] = JsonSerializer.SerializeToElement(true, JsonOpts.Default),
        });
        BroadcastEvent("state_update", changed);
        RefreshStreamDeckKeys();
    }

    /// <summary>The controller's Hz readout ("59.94 Hz · 2 ✕", or "⚠ 240 ≠
    /// 59.94 Hz" on the wrong clock) now comes from the render thread.
    /// Shows repeated frames (DXGI: a vblank showed the old picture again),
    /// the misses the presenter can actually see. "Lost" in the loop timing
    /// only means the thread woke up late, which the one-frame buffer
    /// (cf5cb16) hides.</summary>
    private void PostNativeFrameStats()
    {
        var output = DisplayForm?.Output;
        if (output == null) return;
        var st = output.Stats;
        if (st.LoopHz <= 0) return;

        var repeated = st.TotalRepeated - _lastTotalRepeated;
        _lastTotalRepeated = st.TotalRepeated;

        var stats = new Dictionary<string, object>
        {
            ["kind"] = "live",
            ["hz"] = Math.Round(st.LoopHz, 2),
            ["jitterMs"] = Math.Round(st.JitterMs, 2),
            ["drops"] = Math.Max(0, repeated),
            ["playing"] = st.Playing,
            ["viewport"] = new { w = st.Width, h = st.Height },
        };
        var outHz = CachedOutputHz();
        if (outHz > 0) stats["outputHz"] = Math.Round(outHz, 2);
        PostEvent(_controllerView, "frame_stats", stats);
        PostEvent(_controllerView, "net_output_status", NetOutputInfo());
    }

    // ---- OMT / NDI output (3.0.0.13, Peter 2026-12-07: one of the two, in
    // addition to the prompter monitor; see Native/NetOutput.cs) ----

    private volatile NetOutput? _netOutput;
    private string NetOutputPath => Path.Combine(Path.GetDirectoryName(_apiEnabledPath)!, "net-output.json");

    private sealed record NetPrefs(string Mode = "off", string Name = "fast video teleprompter", int Height = 1080,
                                   bool Rate50 = true, bool LikePrompter = false);

    private NetPrefs ReadNetPrefs()
    {
        try
        {
            if (File.Exists(NetOutputPath))
                return JsonSerializer.Deserialize<NetPrefs>(File.ReadAllText(NetOutputPath), JsonOpts.Default) ?? new NetPrefs();
        }
        catch { }
        return new NetPrefs();
    }

    private static NetPrefs Sanitize(NetPrefs p) => p with
    {
        Mode = p.Mode is "omt" or "ndi" ? p.Mode : "off",
        Name = string.IsNullOrWhiteSpace(p.Name) ? "fast video teleprompter" : p.Name.Trim()[..Math.Min(p.Name.Trim().Length, 60)],
        Height = p.Height >= 1080 ? 1080 : 720,
    };

    // Start/stop run one after another on a background chain, never on the UI
    // thread: stopping waits for the output thread, which may sit in
    // omt_send/NDI for a while; the old sender must be gone before a new one
    // with the same name is created.
    private Task _netChain = Task.CompletedTask;
    private readonly object _netChainLock = new();

    private void StartNetOutput()
    {
        var prefs = Sanitize(ReadNetPrefs());
        var output = DisplayForm?.Output;
        var old = _netOutput;
        _netOutput = null;
        lock (_netChainLock)
            _netChain = _netChain.ContinueWith(_ =>
            {
                old?.Dispose();
                if (prefs.Mode == "off" || output == null) return;
                _netOutput = new NetOutput(output, new NetOutput.Settings(prefs.Mode == "ndi", prefs.Name, prefs.Height, prefs.Rate50, prefs.LikePrompter));
            }, TaskScheduler.Default);
    }

    private void StopNetOutput()
    {
        var old = _netOutput;
        _netOutput = null;
        lock (_netChainLock)
            _netChain = _netChain.ContinueWith(_ => old?.Dispose(), TaskScheduler.Default);
    }

    private object SetNetOutput(JsonElement payload)
    {
        var p = Sanitize(JsonSerializer.Deserialize<NetPrefs>(payload.GetRawText(), JsonOpts.Default) ?? new NetPrefs());
        try { File.WriteAllText(NetOutputPath, JsonSerializer.Serialize(p, JsonOpts.Default)); } catch { }
        StartNetOutput();
        return NetOutputInfo();
    }

    /// <summary>Settings + live status for the controller ("net_output_status").</summary>
    private object NetOutputInfo()
    {
        var p = Sanitize(ReadNetPrefs());
        var n = _netOutput;
        return new
        {
            mode = p.Mode, name = p.Name, height = p.Height, rate50 = p.Rate50, likePrompter = p.LikePrompter,
            running = n != null && n.Error.Length == 0 && n.Fps > 0,
            fps = n == null ? 0 : Math.Round(n.Fps, 2),
            // OMT and NDI both open two connections per receiver.
            receivers = n == null ? 0 : (n.Connections + 1) / 2,
            dropped = n?.Dropped ?? 0,
            error = n?.Error ?? "",
            address = n?.Address ?? "",
            ndiAvailable = NdiNative.Load(),
        };
    }

    private bool _previewAttached;

    /// <summary>Test switch (--nopreview): leave the native preview off, to
    /// measure whether it costs the prompter output anything.</summary>
    public static bool PreviewDisabled { get; set; }

    private void HandlePreviewRect(JsonElement d)
    {
        var form = ControllerForm;
        var output = DisplayForm?.Output;
        if (form == null || output == null || PreviewDisabled) return;

        double Num(string k) => d.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;
        var dpr = Num("dpr");
        var size = form.SetPreviewRect(Num("x"), Num("y"), Num("w"), Num("h"), dpr);

        if (!_previewAttached)
        {
            _previewAttached = true;
            output.AttachPreview(form.PreviewHandle);
        }
        var text = d.TryGetProperty("blankText", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
        output.SetPreview(size.Width, size.Height, dpr > 0 ? dpr : 1, text ?? "");
    }

    private void StopNativeStats()
    {
        _nativeStatsTimer?.Stop();
        _nativeStatsTimer?.Dispose();
        _nativeStatsTimer = null;
    }

    private static string SnapshotString(Dictionary<string, JsonElement> s, string key, string fallback) =>
        s.TryGetValue(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? fallback : fallback;

    private static double SnapshotNumber(Dictionary<string, JsonElement> s, string key, double fallback) =>
        s.TryGetValue(key, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : fallback;

    private static bool SnapshotBool(Dictionary<string, JsonElement> s, string key, bool fallback) =>
        s.TryGetValue(key, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : fallback;
}
