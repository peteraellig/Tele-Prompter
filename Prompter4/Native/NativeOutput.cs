using System.Collections.Concurrent;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Teleprompter.Services;
using Vortice.Direct2D1;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DirectWrite;
using Vortice.DXGI;
using Vortice.Mathematics;
using D2DFactoryType = Vortice.Direct2D1.FactoryType;
using DWriteFactoryType = Vortice.DirectWrite.FactoryType;
using DCommonAlphaMode = Vortice.DCommon.AlphaMode;
using DCommonPixelFormat = Vortice.DCommon.PixelFormat;
using FeatureLevel = Vortice.Direct3D.FeatureLevel;
using FontStyle = Vortice.DirectWrite.FontStyle;
using InterpolationMode = Vortice.Direct2D1.InterpolationMode;

namespace Teleprompter.Native;

/// <summary>
/// The native prompter output: one borderless window on the prompter
/// monitor, a flip-model swapchain on the GPU that drives that monitor, and
/// a dedicated render thread whose pace comes from *that* monitor — not from
/// the (240 Hz) laptop panel, which is what made the WebView2 output stutter
/// in Prompter2.
///
/// Per frame the scroll position advances by a fixed step (speed ÷ the
/// monitor's exact refresh rate), counted in whole displayed frames, so
/// timer wobble never turns into uneven motion. "Integer" mode then draws at
/// the nearest whole pixel; "subpixel" mode draws at the exact fractional
/// position with unsnapped grayscale text.
///
/// Threading: every Direct3D/Direct2D object lives on the render thread
/// only. Other threads talk to it through the volatile/locked fields and
/// the command queue below. If the GPU device is lost (driver reset,
/// monitor re-plugged) the thread rebuilds everything and carries on with
/// the same position and settings — on air, the picture must come back by
/// itself.
/// </summary>
public sealed class NativeOutput : IDisposable
{
    private const float ReadingLineFraction = 1f / 3f;

    // One picture in reserve. Measured 2026-12-06 (PresentMon + own counters):
    // with latency 1, a vblank was missed whenever Windows handed the render
    // thread its "next frame" signal one refresh late (GPU 0.2 ms, CPU < 10 ms,
    // independent flip — the delay is the OS's, not ours). With latency 2 the
    // next picture is already queued and such a late wake-up stays invisible.
    // Cost: 16.7 ms more delay between a command and the screen — irrelevant
    // for a prompter.
    private const uint OutputFrameLatency = 2;
    private const uint OutputBuffers = 3;

    private readonly IntPtr _hwnd;
    private string _deviceName;
    private readonly Thread _thread;
    private volatile bool _stop;

    // ---- cross-thread inputs ----
    private SceneSettings _pendingScene = new();
    private readonly object _sceneLock = new();
    private volatile bool _sceneDirty = true;
    private volatile bool _playing;
    private double _speed = 150; // px/s, read via Volatile
    // Subpixel by default — Peter, 2026-12-06: at 20 px/s whole pixels step
    // visibly (1 px every 3rd frame), subpixel glides; no difference at
    // higher speeds and no lost frames in clean runs either way.
    private volatile bool _subpixel = true;
    private volatile bool _showHud;
    private volatile int _clockMode = (int)ClockMode.Swapchain;
    private volatile bool _reinitRequested;
    private int _pendingW, _pendingH;
    private volatile bool _resizeRequested;
    private readonly ConcurrentQueue<Action> _commands = new();

    private volatile OutputStats _stats = new();
    private volatile ProgressSnapshot? _progress;

    // Position for NetOutput (OMT/NDI), renewed every frame: a struct under a
    // tiny lock, no allocation per frame.
    private readonly object _motionLock = new();
    private Motion _motion;

    /// <summary>Raised on the render thread when scrolling reaches the end of the text.</summary>
    public event Action? ScrollEnded;

    public NativeOutput(IntPtr hwnd, string deviceName, int width, int height)
    {
        _hwnd = hwnd;
        _deviceName = deviceName;
        _pendingW = width;
        _pendingH = height;
        _thread = new Thread(RenderThread) { IsBackground = true, Name = "Prompter render", Priority = ThreadPriority.Highest };
        _thread.Start();
    }

    // ---- public, thread-safe API ----

    public OutputStats Stats => _stats;

    /// <summary>Reading progress for the bar under the preview, renewed 4× a
    /// second on the render thread (null until the first scene).</summary>
    public ProgressSnapshot? Progress => _progress;

    /// <summary>Where the text is right now (render thread, every frame). Any thread.</summary>
    public Motion CurrentMotion { get { lock (_motionLock) return _motion; } }

    /// <summary>The look the render thread is (about to be) showing. Any thread.</summary>
    public SceneSettings LatestScene { get { lock (_sceneLock) return _pendingScene; } }

    public bool Playing { get => _playing; set => _playing = value; }
    public double Speed { get => Volatile.Read(ref _speed); set => Volatile.Write(ref _speed, Math.Clamp(value, 1, 2000)); }
    public bool Subpixel { get => _subpixel; set => _subpixel = value; }
    public bool ShowHud { get => _showHud; set => _showHud = value; }
    public ClockMode Clock { get => (ClockMode)_clockMode; set => _clockMode = (int)value; }

    public void SetScene(SceneSettings scene)
    {
        lock (_sceneLock) _pendingScene = scene;
        _sceneDirty = true;
    }

    public void Resize(int width, int height)
    {
        Interlocked.Exchange(ref _pendingW, width);
        Interlocked.Exchange(ref _pendingH, height);
        _resizeRequested = true;
    }

    /// <summary>Monitor layout changed: find the output again and rebuild the device.</summary>
    public void Reinitialize(string deviceName)
    {
        _commands.Enqueue(() => _deviceName = deviceName);
        _reinitRequested = true;
    }

    /// <summary>Back to the resting position (black start or first line on the reading line).</summary>
    public void Reset() => _commands.Enqueue(() => { _atRest = true; _scroll = RestScroll(); });

    /// <summary>+1 = forward, -1 = back; page = nearly one screen height.</summary>
    public void Nudge(int direction, bool page) => _commands.Enqueue(() =>
    {
        _atRest = false;
        _scroll += (direction < 0 ? -1 : 1) * (page ? _stageH * 0.9 : _scene.LineStep);
    });

    /// <summary>Mouse wheel over the preview while the prompter stands still:
    /// moves the text by hand, never past its beginning or end.</summary>
    public void ScrollBy(double lines, double pages) => _commands.Enqueue(() =>
    {
        if (_playing) return;
        var min = RestScroll();
        var max = Math.Max(min, EndScroll());
        _scroll = Math.Clamp(_scroll + lines * _scene.LineStep + pages * _stageH * 0.9, min, max);
        _atRest = _scroll <= min;
    });

    public void JumpToCue(string label) => _commands.Enqueue(() =>
    {
        var y = _scene.CueY(label);
        if (y == null) return;
        _atRest = false;
        // Cue lands on the reading line: stageH - scroll + y = stageH/3.
        _scroll = _stageH * (1 - ReadingLineFraction) + y.Value;
    });

    // ---- live preview (controller window) ----

    private readonly object _previewLock = new();
    private IntPtr _pendingPreviewHwnd;
    private int _pendingPreviewW, _pendingPreviewH;
    private float _pendingPreviewDpr = 1f;
    private string _pendingPreviewText = "";
    private volatile bool _previewDirty;

    /// <summary>The controller's native preview child window.</summary>
    public void AttachPreview(IntPtr hwnd)
    {
        lock (_previewLock) _pendingPreviewHwnd = hwnd;
        _previewDirty = true;
    }

    /// <summary>Preview size in physical pixels (0 = hidden), page scale and the
    /// localized "prompter blanked" warning text.</summary>
    public void SetPreview(int width, int height, double dpr, string blankText)
    {
        lock (_previewLock)
        {
            _pendingPreviewW = width;
            _pendingPreviewH = height;
            _pendingPreviewDpr = (float)dpr;
            _pendingPreviewText = blankText;
        }
        _previewDirty = true;
    }

    public void Dispose()
    {
        _stop = true;
        _thread.Join(2000);
    }

    // ---- render-thread state (only touched on the render thread) ----

    private SceneSettings? _activeScene;
    private TextScene _scene = null!;
    private double _scroll;      // how far the content has moved up from the black-start rest
    private bool _atRest = true;
    private float _stageW, _stageH;
    private int _width, _height;
    private double _monitorHz;
    private double _periodSec;

    private IDXGIFactory2? _factory;
    private IDXGIAdapter1? _adapter;
    private IDXGIOutput? _output;
    private ID3D11Device? _device;
    private ID3D11DeviceContext? _context;
    private IDXGISwapChain1? _swap;
    private IntPtr _waitable;
    private ID2D1Factory1? _d2dFactory;
    private ID2D1Device? _d2dDevice;
    private ID2D1DeviceContext? _dc;
    private ID2D1Bitmap1? _target;
    private IDWriteFactory? _dw;
    private ID2D1SolidColorBrush? _textBrush, _pillBg, _pillText, _arrowBrush, _hudBrush, _hudBg;
    private ID2D1PathGeometry? _arrow;
    private IDWriteTextFormat? _hudFormat;
    private string _adapterName = "", _outputName = "";
    private string _threadTuning = "";

    /// <summary>Set by Program at start: process-wide power throttling opt-out succeeded.</summary>
    public static bool ProcessThrottleOff { get; set; }
    private readonly PreviewSurface _preview = new();
    private GpuFrameTimer? _gpuTimer;
    private float _previewDpr = 1f;
    private string _previewText = "";

    private void ApplyPreview()
    {
        _previewDirty = false;
        IntPtr hwnd; int w, h;
        lock (_previewLock)
        {
            hwnd = _pendingPreviewHwnd;
            w = _pendingPreviewW;
            h = _pendingPreviewH;
            _previewDpr = _pendingPreviewDpr;
            _previewText = _pendingPreviewText;
        }
        _preview.Ensure(_factory!, _device!, _dc!, _d2dFactory!, hwnd, w, h);
    }

    private void RenderThread()
    {
        _threadTuning = ProcessTuning.ApplyToRenderThread();
        while (!_stop)
        {
            try
            {
                InitDevice();
                RunLoop();
            }
            catch (Exception ex)
            {
                _stats = _stats with { Error = ex.Message };
                FrameStatsLog.WriteText($"native-output error: {ex.GetType().Name}: {ex.Message} – rebuilding");
                Thread.Sleep(250);
            }
            finally
            {
                ReleaseDevice();
            }
        }
    }

    private void InitDevice()
    {
        _reinitRequested = false;
        _resizeRequested = false;
        _width = Math.Max(1, Volatile.Read(ref _pendingW));
        _height = Math.Max(1, Volatile.Read(ref _pendingH));

        _factory = DXGI.CreateDXGIFactory2<IDXGIFactory2>(false);

        // Use the adapter that actually drives the prompter monitor. On a
        // hybrid-GPU laptop the HDMI port often hangs off the discrete GPU;
        // rendering on the other one would add a cross-adapter copy and
        // keep the swapchain from flipping straight to that screen.
        for (uint a = 0; _adapter == null && _factory.EnumAdapters1(a, out var adapter).Success; a++)
        {
            for (uint o = 0; adapter.EnumOutputs(o, out var output).Success; o++)
            {
                if (string.Equals(output.Description.DeviceName, _deviceName, StringComparison.OrdinalIgnoreCase))
                {
                    _adapter = adapter;
                    _output = output;
                    break;
                }
                output.Dispose();
            }
            if (_adapter == null) adapter.Dispose();
        }
        if (_adapter == null) throw new InvalidOperationException($"Kein DXGI-Ausgang für {_deviceName} gefunden.");
        _adapterName = _adapter.Description1.Description;
        _outputName = _output!.Description.DeviceName;

        var levels = new[] { FeatureLevel.Level_11_1, FeatureLevel.Level_11_0, FeatureLevel.Level_10_1, FeatureLevel.Level_10_0 };
        D3D11.D3D11CreateDevice(_adapter, DriverType.Unknown, DeviceCreationFlags.BgraSupport, levels,
            out _device, out _, out _context).CheckError();

        var desc = new SwapChainDescription1
        {
            Width = (uint)_width,
            Height = (uint)_height,
            Format = Format.B8G8R8A8_UNorm,
            BufferCount = OutputBuffers,
            BufferUsage = Usage.RenderTargetOutput,
            SampleDescription = new SampleDescription(1, 0),
            Scaling = Scaling.Stretch,
            SwapEffect = SwapEffect.FlipDiscard,
            AlphaMode = Vortice.DXGI.AlphaMode.Ignore,
            Flags = SwapChainFlags.FrameLatencyWaitableObject,
        };
        _swap = _factory.CreateSwapChainForHwnd(_device, _hwnd, desc, null, null);
        _factory.MakeWindowAssociation(_hwnd, WindowAssociationFlags.IgnoreAltEnter);
        using (var sc2 = _swap.QueryInterface<IDXGISwapChain2>())
        {
            sc2.MaximumFrameLatency = OutputFrameLatency;
            _waitable = sc2.FrameLatencyWaitableObject;
        }

        _d2dFactory = D2D1.D2D1CreateFactory<ID2D1Factory1>(D2DFactoryType.SingleThreaded);
        using (var dxgiDevice = _device.QueryInterface<IDXGIDevice>())
            _d2dDevice = _d2dFactory.CreateDevice(dxgiDevice);
        _dc = _d2dDevice.CreateDeviceContext(DeviceContextOptions.None);
        _dc.TextAntialiasMode = Vortice.Direct2D1.TextAntialiasMode.Grayscale;
        _dc.AntialiasMode = AntialiasMode.PerPrimitive;
        CreateTarget();

        _dw ??= DWrite.DWriteCreateFactory<IDWriteFactory>(DWriteFactoryType.Shared);
        _scene = new TextScene(_dw);
        _gpuTimer = new GpuFrameTimer(_device);
        _pillBg = _dc.CreateSolidColorBrush(new Color4(1f, 0xd2 / 255f, 0x3f / 255f, 1f));
        _pillText = _dc.CreateSolidColorBrush(new Color4(0x14 / 255f, 0x18 / 255f, 0x1f / 255f, 1f));
        _arrowBrush = _dc.CreateSolidColorBrush(new Color4(1f, 1f, 1f, 1f));
        _hudBrush = _dc.CreateSolidColorBrush(new Color4(1f, 1f, 1f, 1f));
        _hudBg = _dc.CreateSolidColorBrush(new Color4(0f, 0f, 0f, 0.75f));
        _textBrush = _dc.CreateSolidColorBrush(new Color4(1f, 1f, 1f, 1f));
        _hudFormat = _dw.CreateTextFormat("Consolas", null, FontWeight.Normal, FontStyle.Normal, FontStretch.Normal, 22f, "de-ch");

        // Arrow from the old display page: 24-unit triangle (4,4)-(20,12)-(4,20), 68 px, left 20 px.
        _arrow = _d2dFactory.CreatePathGeometry();
        using (var sink = _arrow.Open())
        {
            const float s = 68f / 24f;
            sink.BeginFigure(new Vector2(4 * s, 4 * s), FigureBegin.Filled);
            sink.AddLine(new Vector2(20 * s, 12 * s));
            sink.AddLine(new Vector2(4 * s, 20 * s));
            sink.EndFigure(FigureEnd.Closed);
            sink.Close();
        }

        _monitorHz = 0;
        try { _monitorHz = DisplayModeInfo.GetCurrentMode(_deviceName)?.Hz ?? 0; } catch { }
        _periodSec = _monitorHz > 1 ? 1.0 / _monitorHz : 1.0 / 60.0;

        _activeScene = null;
        _sceneDirty = true;
        _previewDirty = true;
        FrameStatsLog.WriteText($"native-output start adapter=\"{_adapterName}\" output={_outputName} " +
                                $"size={_width}x{_height} monitorHz={_monitorHz:0.000} clock={Clock} " +
                                $"processThrottleOff={ProcessThrottleOff} {_threadTuning}");
    }

    private void CreateTarget()
    {
        using var surface = _swap!.GetBuffer<IDXGISurface>(0);
        var props = new BitmapProperties1(new DCommonPixelFormat(Format.B8G8R8A8_UNorm, DCommonAlphaMode.Ignore),
            96, 96, BitmapOptions.Target | BitmapOptions.CannotDraw);
        _target = _dc!.CreateBitmapFromDxgiSurface(surface, props);
        _dc.Target = _target;
    }

    private void DoResize()
    {
        _resizeRequested = false;
        var w = Math.Max(1, Volatile.Read(ref _pendingW));
        var h = Math.Max(1, Volatile.Read(ref _pendingH));
        if (w == _width && h == _height) return;
        _dc!.Target = null;
        _target?.Dispose();
        _target = null;
        _swap!.ResizeBuffers(OutputBuffers, (uint)w, (uint)h, Format.Unknown, SwapChainFlags.FrameLatencyWaitableObject).CheckError();
        _width = w;
        _height = h;
        CreateTarget();
        _sceneDirty = true; // stage size changed → relayout
        _activeScene = null;
        FrameStatsLog.WriteText($"native-output resize {w}x{h}");
    }

    private void ReleaseDevice()
    {
        _scene?.Dispose();
        _gpuTimer?.Dispose(); _gpuTimer = null;
        _preview.Release(_dc);
        _sceneBitmap?.Dispose(); _sceneBitmap = null;
        _arrow?.Dispose(); _arrow = null;
        _hudFormat?.Dispose(); _hudFormat = null;
        _textBrush?.Dispose(); _pillBg?.Dispose(); _pillText?.Dispose(); _arrowBrush?.Dispose(); _hudBrush?.Dispose(); _hudBg?.Dispose();
        _textBrush = _pillBg = _pillText = _arrowBrush = _hudBrush = _hudBg = null;
        if (_dc != null) _dc.Target = null;
        _target?.Dispose(); _target = null;
        _dc?.Dispose(); _dc = null;
        _d2dDevice?.Dispose(); _d2dDevice = null;
        _d2dFactory?.Dispose(); _d2dFactory = null;
        _swap?.Dispose(); _swap = null; // the waitable handle belongs to the swapchain
        _waitable = IntPtr.Zero;
        _context?.ClearState(); _context?.Dispose(); _context = null;
        _device?.Dispose(); _device = null;
        _output?.Dispose(); _output = null;
        _adapter?.Dispose(); _adapter = null;
        _factory?.Dispose(); _factory = null;
    }

    // ---- the loop ----

    private long _totalLost, _totalRepeats;
    // Playing time so far (only grows) - the hub weights rate samples by it.
    private double _playSec;

    private const int Ring = 240;
    private readonly double[] _intervals = new double[Ring];
    private int _ringCount, _ringPos;

    private void RunLoop()
    {
        var qpcFreq = (double)Stopwatch.Frequency;
        long last = 0;
        long windowStart = Stopwatch.GetTimestamp();
        long progressStart = 0;
        int windowLost = 0, windowRepeats = 0;
        bool haveSync = false;
        long syncRefresh0 = 0, syncQpc0 = 0;
        uint lastPresentCount = 0, lastSyncRefresh = 0;
        double drawMsMax = 0, waitMsMax = 0, presentMsMax = 0;
        int waitTimeouts = 0;
        bool wasPlaying = false;
        int lastGcCount = GC.CollectionCount(0);
        RunStats? run = null;
        long frameNo = 0;
        int extraSteps = 0;
        var gpuResults = new List<(long Frame, double GpuMs, double CpuDrawMs)>(Ring);
        // Frames that came after a lost vblank, waiting for the GPU time of the frame before them.
        var lostPending = new Dictionary<long, (int Lost, double WaitMs)>();

        while (!_stop && !_reinitRequested)
        {
            // Frame pacing. The waitable is signalled when the swapchain can
            // take a new frame — with maximum latency 1 that is once per
            // displayed frame of the prompter monitor.
            var tw = Stopwatch.GetTimestamp();
            var waitResult = WaitForSingleObjectEx(_waitable, 100, true);
            if (waitResult != 0) waitTimeouts++;
            var waitMs = (Stopwatch.GetTimestamp() - tw) * 1000 / qpcFreq;
            waitMsMax = Math.Max(waitMsMax, waitMs);
            frameNo++;
            var clock = Clock;
            if (clock == ClockMode.OutputVBlank) _output!.WaitForVBlank();

            var now = Stopwatch.GetTimestamp();
            var dtSec = last == 0 ? _periodSec : (now - last) / qpcFreq;
            last = now;
            RecordInterval(dtSec * 1000);

            // Wake-ups since the last picture by the clock (normally 1). With a
            // picture in reserve a late wake-up is NOT a missed vblank, so this
            // only feeds the "lost" diagnostics (= late wake-ups); movement
            // follows DXGI's real counters below when they're available.
            var frames = (int)Math.Clamp(Math.Round(dtSec / _periodSec), 1, 8);

            if (_resizeRequested) DoResize();
            while (_commands.TryDequeue(out var cmd)) cmd();
            if (_sceneDirty) ApplyScene();
            if (_previewDirty) ApplyPreview();

            var playing = _playing;
            var speedNow = Speed;
            var step = speedNow * _periodSec;
            var scrollBefore = _scroll;
            if (playing)
            {
                _atRest = false;
                // One step per displayed picture; after a really repeated
                // vblank (DXGI) one extra step, so the reading speed stays exact.
                var steps = haveSync ? 1 + extraSteps : frames;
                extraSteps = 0;
                _scroll += step * steps;
                windowLost += frames - 1;
                _totalLost += frames - 1;
                if (frames > 1) lostPending[frameNo] = (frames - 1, waitMs);
                var end = EndScroll();
                if (_scroll >= end)
                {
                    _scroll = end;
                    _playing = false;
                    playing = false;
                    try { ScrollEnded?.Invoke(); } catch { }
                }
                _playSec += dtSec;
            }
            lock (_motionLock)
                _motion = new Motion(_scroll, speedNow, playing, now, _stageW, _stageH, EndScroll());
            if ((now - progressStart) / qpcFreq >= 0.25)
            {
                progressStart = now;
                var readY = ReadingY(_scroll);
                _progress = new ProgressSnapshot(_scene.WeightAbove(readY), _scene.TotalWeight,
                    _playSec, playing, playing ? speedNow * LocalDensity(readY) : double.NaN, _scene.Languages);
            }

            var t0 = Stopwatch.GetTimestamp();
            _gpuTimer!.BeginFrame(_context!, frameNo);
            Draw();
            var drawMs = (Stopwatch.GetTimestamp() - t0) * 1000 / qpcFreq;
            _gpuTimer.EndFrame(_context!, drawMs);
            if (drawMs > drawMsMax) drawMsMax = drawMs;

            var tp = Stopwatch.GetTimestamp();
            var hr = _swap!.Present(clock == ClockMode.OutputVBlank ? 0u : 1u, PresentFlags.None);
            presentMsMax = Math.Max(presentMsMax, (Stopwatch.GetTimestamp() - tp) * 1000 / qpcFreq);
            hr.CheckError(); // device removed/reset → exception → rebuild
            _preview.Present();

            // Why was a vblank missed? Look at the frame *before* the late one:
            // slow CPU drawing, slow GPU work, or a long wait for the swapchain
            // (= picture handed over late by the GPU queue/compositor).
            gpuResults.Clear();
            _gpuTimer.Poll(_context!, gpuResults);
            foreach (var r in gpuResults)
            {
                if (run != null)
                {
                    run.GpuMsMax = Math.Max(run.GpuMsMax, r.GpuMs);
                    if (r.GpuMs > 8) run.SlowGpu++;
                }
                if (!lostPending.Remove(r.Frame + 1, out var lp) || run == null) continue;
                if (r.CpuDrawMs > 12) run.LostDraw += lp.Lost;
                else if (r.GpuMs > 10) run.LostGpu += lp.Lost;
                else if (lp.WaitMs > 20) run.LostWait += lp.Lost;
                else run.LostOther += lp.Lost;
            }
            if (lostPending.Count > 0)
                foreach (var key in lostPending.Keys.Where(k => k < frameNo - 30).ToList())
                {
                    if (run != null) run.LostUnknown += lostPending[key].Lost; // no GPU time for that frame
                    lostPending.Remove(key);
                }

            // DXGI's own counters: how many vblanks passed vs. how many
            // new pictures were shown. A vblank without a new picture is a
            // repeated frame = a visible hitch.
            var repeatsNow = 0;
            if (_swap.GetFrameStatistics(out var fs).Success && fs.SyncRefreshCount != 0)
            {
                if (!haveSync)
                {
                    haveSync = true;
                    syncRefresh0 = fs.SyncRefreshCount; syncQpc0 = fs.SyncQPCTime;
                }
                else if (playing && wasPlaying && fs.PresentCount != lastPresentCount)
                {
                    var dRefresh = (int)(fs.SyncRefreshCount - lastSyncRefresh);
                    var dPresent = (int)(fs.PresentCount - lastPresentCount);
                    if (dRefresh > dPresent) repeatsNow = dRefresh - dPresent;
                    extraSteps = Math.Min(8, extraSteps + repeatsNow);
                }
                lastPresentCount = fs.PresentCount;
                lastSyncRefresh = fs.SyncRefreshCount;
            }

            // One summary per playback run, for frame-stats.log.
            // A change of clock or pixel mode mid-run closes the run, so each
            // log line describes exactly one combination.
            if (playing && run != null && (run.Clock != clock || run.Subpixel != _subpixel))
            {
                LogRun(run, now);
                run = null;
            }
            if (playing && run == null) run = new RunStats
            {
                Start = now, Speed = Speed, Subpixel = _subpixel, Clock = clock,
                Gc0 = GC.CollectionCount(0), Gc1 = GC.CollectionCount(1), Gc2 = GC.CollectionCount(2),
                GcPause = GC.GetTotalPauseDuration(),
                PreviewSkipped0 = _preview.Skipped,
                SpeedMin = speedNow, SpeedMax = speedNow, SpeedLast = speedNow,
                PreviewPresented0 = _preview.Presented, PreviewStillDrawing0 = _preview.StillDrawing,
            };
            if (playing && run != null && !run.PreviewCountersStarted
                && _preview.TryGetDisplayCounters(out var pShown0, out var pRefresh0))
            {
                run.PreviewCountersStarted = true;
                run.PreviewShown0 = pShown0; run.PreviewRefresh0 = pRefresh0;
            }
            if (playing && run != null)
            {
                run.Frames++;
                // Is the speed steady, and does the text move every picture?
                // (Peter on .102: text stands still, then jumps.)
                run.SpeedMin = Math.Min(run.SpeedMin, speedNow);
                run.SpeedMax = Math.Max(run.SpeedMax, speedNow);
                if (speedNow != run.SpeedLast) { run.SpeedChanges++; run.SpeedLast = speedNow; }
                if (_scroll <= scrollBefore && _scroll < EndScroll()) run.StillFrames++;
                run.Lost += frames - 1;
                // Did a .NET garbage collection (which pauses this thread too) happen since the last frame?
                var gcNow = GC.CollectionCount(0);
                if (frames > 1 && gcNow != lastGcCount) run.LostWithGc += frames - 1;
                lastGcCount = gcNow;
                run.MaxGapMs = Math.Max(run.MaxGapMs, dtSec * 1000);
                run.Repeats += repeatsNow;
                run.PresentMsMax = Math.Max(run.PresentMsMax, presentMsMax);
                if (drawMs > run.DrawMsMax) run.Worst = _lastSections;
                run.SceneMax = Math.Max(run.SceneMax, _lastSections.Scene);
                run.OutputMax = Math.Max(run.OutputMax, _lastSections.Output);
                run.PreviewMax = Math.Max(run.PreviewMax, _lastSections.Preview + _lastSections.End);
                run.DrawMsMax = Math.Max(run.DrawMsMax, drawMs);
                if (drawMs > 8) run.SlowDraws++;
                if (waitResult != 0) run.WaitTimeouts++;
            }
            windowRepeats += repeatsNow;
            if (playing) _totalRepeats += repeatsNow;
            if (!playing && wasPlaying && run != null)
            {
                LogRun(run, now);
                run = null;
            }
            wasPlaying = playing;

            // Publish stats twice a second.
            if ((now - windowStart) / qpcFreq >= 0.5)
            {
                double syncHz = double.NaN;
                // Per window, not since start: the vblank counter restarts when
                // Windows switches presentation path (composed ↔ independent flip).
                if (haveSync && _swap.GetFrameStatistics(out var fs2).Success)
                {
                    var dQpc = fs2.SyncQPCTime - syncQpc0;
                    var dRefresh = (long)fs2.SyncRefreshCount - syncRefresh0;
                    if (dQpc > 0 && dRefresh > 0)
                    {
                        var hz = dRefresh / (dQpc / qpcFreq);
                        if (hz is > 20 and < 500) syncHz = hz;
                    }
                    syncRefresh0 = fs2.SyncRefreshCount;
                    syncQpc0 = fs2.SyncQPCTime;
                }
                var (median, jitter) = IntervalStats();
                _stats = new OutputStats
                {
                    Adapter = _adapterName, Output = _outputName, Width = _width, Height = _height,
                    MonitorHz = _monitorHz, LoopHz = median > 0 ? 1000 / median : 0, JitterMs = jitter,
                    SyncHz = syncHz, LostFrames = windowLost, TotalLost = _totalLost, TotalRepeated = _totalRepeats, RepeatedFrames = haveSync ? windowRepeats : -1,
                    DrawMs = drawMsMax, WaitMs = waitMsMax, PresentMs = presentMsMax, WaitTimeouts = waitTimeouts, StepPx = step, ScrollPx = _scroll, Playing = playing,
                    Subpixel = _subpixel, Clock = clock,
                };
                windowStart = now;
                windowLost = windowRepeats = 0;
                drawMsMax = waitMsMax = presentMsMax = 0;
                waitTimeouts = 0;
            }
        }

        // Closed or rebuilt while still scrolling: still log what this run got.
        if (run != null) LogRun(run, Stopwatch.GetTimestamp());
    }

    private void LogRun(RunStats run, long now)
    {
        if (run.Frames <= 10) return;
        var qpcFreq = (double)Stopwatch.Frequency;
        var st = _stats;
        // Preview on the controller monitor: pictures handed over, refused,
        // shown (DXGI) and that monitor's vblanks. refreshes − shown = vblanks
        // that showed the old preview picture again (= visible stutter).
        var previewDisplay = "-";
        if (run.PreviewCountersStarted && _preview.TryGetDisplayCounters(out var pShown, out var pRefresh)
            && pShown >= run.PreviewShown0 && pRefresh >= run.PreviewRefresh0)
            previewDisplay = $"{pShown - run.PreviewShown0}/{pRefresh - run.PreviewRefresh0}";
        var previewInfo = $"previewPresented={_preview.Presented - run.PreviewPresented0} " +
                          $"previewStillDrawing={_preview.StillDrawing - run.PreviewStillDrawing0} " +
                          $"previewShown/refreshes={previewDisplay} ";
        FrameStatsLog.WriteText(
            $"native-run duration={(now - run.Start) / qpcFreq:0.0}s frames={run.Frames} lost={run.Lost} " +
            $"repeated={run.Repeats} maxGapMs={run.MaxGapMs:0.0} presentMaxMs={run.PresentMsMax:0.0} waitTimeouts={run.WaitTimeouts} speed={run.Speed:0} " +
            $"speedMin={run.SpeedMin:0} speedMax={run.SpeedMax:0} speedChanges={run.SpeedChanges} stillFrames={run.StillFrames} " +
            $"subpixel={run.Subpixel} clock={run.Clock} loopHz={MedianHz():0.00} jitterMs={st.JitterMs:0.00} " +
            $"dxgiHz={(double.IsNaN(st.SyncHz) ? "-" : st.SyncHz.ToString("0.000"))} drawMaxMs={run.DrawMsMax:0.00} slowDraws={run.SlowDraws} " +
            $"partsMaxMs(scene/output/preview)={run.SceneMax:0.0}/{run.OutputMax:0.0}/{run.PreviewMax:0.0} " +
            $"worstFrame(scene/output/preview/end)={run.Worst.Scene:0.0}/{run.Worst.Output:0.0}/{run.Worst.Preview:0.0}/{run.Worst.End:0.0} " +
            $"gc={GC.CollectionCount(0) - run.Gc0}/{GC.CollectionCount(1) - run.Gc1}/{GC.CollectionCount(2) - run.Gc2} " +
            $"gcPauseMs={(GC.GetTotalPauseDuration() - run.GcPause).TotalMilliseconds:0.0} lostWithGc={run.LostWithGc} previewSkipped={_preview.Skipped - run.PreviewSkipped0} " +
            previewInfo +
            $"gpuMaxMs={run.GpuMsMax:0.00} slowGpu={run.SlowGpu} " +
            $"lostBy(draw/gpu/wait/other/unknown)={run.LostDraw}/{run.LostGpu}/{run.LostWait}/{run.LostOther}/{run.LostUnknown} " +
            $"monitorHz={_monitorHz:0.000}");
    }

    /// <summary>Scroll position of the prompter at QPC time <c>Qpc</c>, the
    /// speed it moves with while playing, the stage (upright text frame) size
    /// and the end position. ReadingLine = fraction of the stage height.</summary>
    public readonly record struct Motion(double Scroll, double Speed, bool Playing, long Qpc, float StageW, float StageH, double End)
    {
        public const float ReadingLine = ReadingLineFraction;
    }

    /// <summary>Done/Total = speech units above the reading line / in the
    /// script; PlaySec = playing time so far; Rate = units/s the prompter
    /// moves through right now (speed × local density), NaN when stopped;
    /// Languages = detected script languages ("DE", "DE+FR").</summary>
    public sealed record ProgressSnapshot(double Done, double Total, double PlaySec, bool Playing, double Rate, string Languages);

    private sealed class RunStats
    {
        public long Start;
        public int Frames, Lost, Repeats, SpeedChanges, StillFrames;
        public double SpeedMin, SpeedMax, SpeedLast;
        public long PreviewPresented0, PreviewStillDrawing0, PreviewShown0, PreviewRefresh0;
        public bool PreviewCountersStarted;
        public double MaxGapMs, Speed, PresentMsMax, DrawMsMax;
        public int WaitTimeouts, SlowDraws;
        public double SceneMax, OutputMax, PreviewMax;
        public (double Scene, double Output, double Preview, double End) Worst;
        public int Gc0, Gc1, Gc2, LostWithGc;
        public long PreviewSkipped0;
        public double GpuMsMax;
        public int SlowGpu, LostDraw, LostGpu, LostWait, LostOther, LostUnknown;
        public TimeSpan GcPause;
        public bool Subpixel;
        public ClockMode Clock;
    }

    private void ApplyScene()
    {
        _sceneDirty = false;
        SceneSettings s;
        lock (_sceneLock) s = _pendingScene;

        var sideways = SceneSettings.IsSideways(s.Rotate);
        _stageW = sideways ? _height : _width;
        _stageH = sideways ? _width : _height;

        if (s.NeedsRelayout(_activeScene)) _scene.Build(s, _stageW);
        EnsureSceneBitmap();
        var startModeChanged = _activeScene == null || _activeScene.StartMode != s.StartMode
                               || SceneSettings.IsSideways(_activeScene.Rotate) != sideways;
        _activeScene = s;
        if (startModeChanged && _atRest && !_playing) _scroll = RestScroll();

        _textBrush!.Color = ParseColor(s.TextColor);
    }

    private ID2D1Bitmap1? _sceneBitmap;
    /// <summary>Last frame's drawing time per part (ms): scene text, prompter copy, preview, final EndDraw.</summary>
    private (double Scene, double Output, double Preview, double End) _lastSections;

    private void EnsureSceneBitmap()
    {
        var w = (uint)Math.Max(1, (int)_stageW);
        var h = (uint)Math.Max(1, (int)_stageH);
        if (_sceneBitmap != null)
        {
            var size = _sceneBitmap.PixelSize;
            if (size.Width == w && size.Height == h) return;
            _sceneBitmap.Dispose();
        }
        var props = new BitmapProperties1(new DCommonPixelFormat(Format.B8G8R8A8_UNorm, DCommonAlphaMode.Ignore),
            96, 96, BitmapOptions.Target);
        _sceneBitmap = _dc!.CreateBitmap(new SizeI((int)w, (int)h), IntPtr.Zero, 0, props);
    }

    private double RestScroll() =>
        _activeScene?.StartMode == "ready" ? _stageH * (1 - ReadingLineFraction) : 0;

    /// <summary>Speech units per pixel around the reading line, averaged over
    /// about one screen height (single lines vary too much: an empty line has
    /// no syllables, a full one many). NaN where too little text is in range.</summary>
    private double LocalDensity(double readY)
    {
        var r = _stageH / 2.0;
        var lo = Math.Max(0, readY - r);
        var hi = Math.Min(_scene.ContentHeight, readY + r);
        if (hi - lo < r / 2) return double.NaN;
        return (_scene.WeightAbove(hi) - _scene.WeightAbove(lo)) / (hi - lo);
    }

    /// <summary>Content y that is on the reading line at this scroll position.</summary>
    private double ReadingY(double scroll) => scroll - _stageH * (1 - ReadingLineFraction);

    /// <summary>Last line of text on the reading line.</summary>
    private double EndScroll() => _stageH + _scene.ContentHeight - _stageH * ReadingLineFraction;

    private void Draw()
    {
        var dc = _dc!;
        var black = new Color4(0f, 0f, 0f, 1f);
        var s = _sceneBitmap != null ? _activeScene : null; // no scene picture yet → black only
        dc.BeginDraw();
        var tStart = Stopwatch.GetTimestamp();

        // 1) The scene: upright, unmirrored, stage-sized. Drawn even while
        //    blanked — the preview keeps showing the text then.
        if (s != null)
        {
            dc.Target = _sceneBitmap;
            dc.Transform = Matrix3x2.Identity;
            dc.Clear(black);
            var exactTop = _stageH - _scroll;
            var subpixel = _subpixel;
            var top = subpixel ? (float)exactTop : (float)Math.Round(exactTop);
            _scene.Draw(dc, _textBrush!, _pillBg!, _pillText!, top, _stageH,
                subpixel ? DrawTextOptions.NoSnap : DrawTextOptions.None);

            // Reading-line arrow, centred on 1/3 of the stage height.
            var arrowTop = MathF.Round(_stageH * ReadingLineFraction - 34f);
            dc.Transform = Matrix3x2.CreateTranslation(20f, arrowTop);
            dc.FillGeometry(_arrow!, _arrowBrush!);
            dc.Flush(out _, out _); // measurement: makes D2D do this part now, so it can be timed
        }
        var tScene = Stopwatch.GetTimestamp();

        // 2) The prompter: the scene mirrored/rotated, copied 1:1 (nearest
        //    neighbour, 90° steps are exact), or black when blanked.
        dc.Target = _target;
        dc.Transform = Matrix3x2.Identity;
        dc.Clear(black);
        if (s != null && !s.Blanked)
        {
            dc.Transform = StageTransform(s);
            dc.DrawBitmap(_sceneBitmap!, 1f, InterpolationMode.NearestNeighbor);
        }
        if (_showHud) DrawHud(dc);
        dc.Flush(out _, out _);
        var tOutput = Stopwatch.GetTimestamp();

        // 3) The controller's live preview: the same scene, scaled down.
        if (s != null)
            _preview.Draw(dc, _dw!, _sceneBitmap!, _stageW, _stageH, s.Blanked, _previewText, _previewDpr);
        var tPreview = Stopwatch.GetTimestamp();

        dc.EndDraw().CheckError();
        var tEnd = Stopwatch.GetTimestamp();
        var f = 1000.0 / Stopwatch.Frequency;
        _lastSections = ((tScene - tStart) * f, (tOutput - tScene) * f, (tPreview - tOutput) * f, (tEnd - tPreview) * f);
    }

    /// <summary>Stage (unrotated, unmirrored picture) → window pixels. Same
    /// order as the old CSS "scaleX(flip) rotate(deg)" around the centre;
    /// built from exact 0/±1 entries so 90° steps stay pixel-exact.</summary>
    private Matrix3x2 StageTransform(SceneSettings s)
    {
        var (cos, sin) = s.Rotate switch { 90 => (0f, 1f), 180 => (-1f, 0f), 270 => (0f, -1f), _ => (1f, 0f) };
        var rot = new Matrix3x2(cos, sin, -sin, cos, 0, 0);
        var flip = Matrix3x2.CreateScale(s.Mirror ? -1f : 1f, 1f);
        return Matrix3x2.CreateTranslation(-_stageW / 2f, -_stageH / 2f) * rot * flip
               * Matrix3x2.CreateTranslation(_width / 2f, _height / 2f);
    }

    private void DrawHud(ID2D1DeviceContext dc)
    {
        dc.Transform = Matrix3x2.Identity;
        var st = _stats;
        var text =
            $"Prompter {st.Width}x{st.Height}  Monitor {st.MonitorHz:0.000} Hz  Loop {st.LoopHz:0.00} Hz  DXGI {(double.IsNaN(st.SyncHz) ? "–" : st.SyncHz.ToString("0.00"))} Hz\n" +
            $"Jitter {st.JitterMs:0.00} ms  verloren {st.LostFrames}  wiederholt {(st.RepeatedFrames < 0 ? "–" : st.RepeatedFrames)}  Zeichnen {st.DrawMs:0.00} ms\n" +
            $"Schritt {st.StepPx:0.000} px  {(st.Subpixel ? "Subpixel" : "ganze Pixel")}  Takt {st.Clock}  {st.Adapter}";
        using var layout = _dw!.CreateTextLayout(text, _hudFormat!, 2000f, 200f);
        var m = layout.Metrics;
        dc.FillRectangle(new Rect(0, 0, m.Width + 24, m.Height + 16), _hudBg!);
        dc.DrawTextLayout(new Vector2(12, 8), layout, _hudBrush!);
    }

    private static Color4 ParseColor(string? hex)
    {
        try
        {
            if (hex != null && hex.Length == 7 && hex[0] == '#')
            {
                var v = Convert.ToInt32(hex[1..], 16);
                return new Color4(((v >> 16) & 255) / 255f, ((v >> 8) & 255) / 255f, (v & 255) / 255f, 1f);
            }
        }
        catch { }
        return new Color4(1f, 1f, 1f, 1f);
    }

    // ---- interval statistics ----

    private void RecordInterval(double ms)
    {
        if (ms < 1 || ms > 250) return;
        _intervals[_ringPos] = ms;
        _ringPos = (_ringPos + 1) % Ring;
        if (_ringCount < Ring) _ringCount++;
    }

    private (double Median, double Jitter) IntervalStats()
    {
        if (_ringCount < 10) return (0, 0);
        var arr = new double[_ringCount];
        Array.Copy(_intervals, arr, _ringCount);
        Array.Sort(arr);
        var median = arr[arr.Length / 2];
        for (var i = 0; i < arr.Length; i++) arr[i] = Math.Abs(arr[i] - median);
        Array.Sort(arr);
        return (median, arr[(int)(arr.Length * 0.95)]);
    }

    private double MedianHz()
    {
        var (median, _) = IntervalStats();
        return median > 0 ? 1000 / median : 0;
    }

    // ---- Win32 ----

    [DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObjectEx(IntPtr handle, uint milliseconds, bool alertable);

}
