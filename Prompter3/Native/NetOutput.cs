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

namespace Teleprompter.Native;

/// <summary>
/// The prompter picture as an OMT or NDI source, in addition to the prompter
/// monitor (Peter 2026-12-07: one of the two, 50p or 59.94p, 720p or 1080p).
///
/// Own thread, own Direct3D device, own text layout: whatever happens here
/// (encoding, network, a lost device) cannot slow the prompter monitor down -
/// the render thread only writes one small struct per frame (Motion).
///
/// Own clock: the prompter runs at the monitor's rate (e.g. 59.94 Hz), the
/// network output at 50 or 59.94 fps. Handing over the monitor's pictures
/// would repeat/skip some on a 50p stream - the stutter Prompter3 exists to
/// avoid. So this thread draws its own pictures at its own instants: the
/// position advances by speed × frame period per picture (even steps), and is
/// pulled gently toward the prompter's position (10 % of the difference per
/// picture); a jump (reset, cue, nudge, stop) is taken over at once.
///
/// Same line breaks as the prompter (layout at the prompter's stage width),
/// fitted into the output frame. Upright and unmirrored by default; "like
/// prompter" applies the prompter's mirror/rotation. Blanked prompter = black.
///
/// Readback: the picture is copied into one of three staging textures and
/// read two pictures later (no GPU stall), then sent as BGRA straight from the
/// mapped memory. Output delay therefore ~2 pictures (40 ms at 50p).
/// </summary>
public sealed class NetOutput : IDisposable
{
    public sealed record Settings(bool Ndi, string Name, int Height, bool Rate50, bool LikePrompter)
    {
        public int Width => Height >= 1080 ? 1920 : 1280;
        public int RateN => Rate50 ? 50 : 60000;
        public int RateD => Rate50 ? 1 : 1001;
        public string Describe() => $"{(Ndi ? "NDI" : "OMT")} \"{Name}\" {Width}x{(Width == 1920 ? 1080 : 720)}p{(Rate50 ? "50" : "59.94")}{(LikePrompter ? " like-prompter" : "")}";
    }

    private const int Staging = 3;

    private readonly NativeOutput _source;
    public Settings Config { get; }
    private readonly Thread _thread;
    private volatile bool _stop;
    private VideoSender? _sender;

    // ---- published to the UI thread ----
    private volatile string _error = "";
    private double _fps;
    private long _dropped;
    public string Error => _error;
    public double Fps => Volatile.Read(ref _fps);
    public long Dropped => Interlocked.Read(ref _dropped);
    // Asked of the library only by this output's own thread (once a second):
    // a UI-thread call into libomt waited whenever omt_send was blocked (slow
    // receiver) and froze the controller (Peter 2026-12-07, NUC).
    private volatile int _connections;
    private volatile string _address = "";
    public int Connections => _connections;
    public string Address => _address;

    public NetOutput(NativeOutput source, Settings settings)
    {
        _source = source;
        Config = settings;
        _thread = new Thread(Run) { IsBackground = true, Name = "Prompter net output", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    // ---- render-thread state ----
    private int _w, _h;
    private ID3D11Device? _device;
    private ID3D11DeviceContext? _context;
    private ID3D11Texture2D? _renderTex;
    private readonly ID3D11Texture2D?[] _staging = new ID3D11Texture2D?[Staging];
    private readonly long[] _stagingTs = new long[Staging];
    private ID2D1Factory1? _d2dFactory;
    private ID2D1Device? _d2dDevice;
    private ID2D1DeviceContext? _dc;
    private ID2D1Bitmap1? _target;
    private ID2D1SolidColorBrush? _textBrush, _pillBg, _pillText, _arrowBrush;
    private ID2D1PathGeometry? _arrow;
    private TextScene? _scene;
    private SceneSettings? _activeScene;
    private float _layoutStageW;

    private void Run()
    {
        try
        {
            _sender = new VideoSender(Config.Ndi, Config.Name);
        }
        catch (Exception ex)
        {
            _error = ex.Message;
            FrameStatsLog.WriteText($"net-output {Config.Describe()} sender failed: {ex.Message}");
            return;
        }
        _address = _sender.Address;
        FrameStatsLog.WriteText($"net-output start {Config.Describe()} address={_sender.Address}");

        while (!_stop)
        {
            try
            {
                InitDevice();
                Loop();
            }
            catch (Exception ex)
            {
                _error = ex.Message;
                FrameStatsLog.WriteText($"net-output error: {ex.GetType().Name}: {ex.Message} – rebuilding");
                Thread.Sleep(500);
            }
            finally
            {
                ReleaseDevice();
            }
        }
        // The sender is destroyed here, after the last Send, on this thread -
        // never while a Send may still be running.
        try { _sender.Dispose(); } catch (Exception ex) { FrameStatsLog.WriteText($"net-output dispose error: {ex.Message}"); }
        FrameStatsLog.WriteText($"net-output stop {Config.Describe()}");
    }

    private void InitDevice()
    {
        _w = Config.Width;
        _h = Config.Width == 1920 ? 1080 : 720;
        var levels = new[] { FeatureLevel.Level_11_1, FeatureLevel.Level_11_0, FeatureLevel.Level_10_1, FeatureLevel.Level_10_0 };
        D3D11.D3D11CreateDevice(null, DriverType.Hardware, DeviceCreationFlags.BgraSupport, levels,
            out _device, out _, out _context).CheckError();

        _renderTex = _device!.CreateTexture2D(new Texture2DDescription
        {
            Width = (uint)_w, Height = (uint)_h, MipLevels = 1, ArraySize = 1, Format = Format.B8G8R8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0), Usage = ResourceUsage.Default,
            BindFlags = BindFlags.RenderTarget | BindFlags.ShaderResource,
        });
        for (var i = 0; i < Staging; i++)
            _staging[i] = _device.CreateTexture2D(new Texture2DDescription
            {
                Width = (uint)_w, Height = (uint)_h, MipLevels = 1, ArraySize = 1, Format = Format.B8G8R8A8_UNorm,
                SampleDescription = new SampleDescription(1, 0), Usage = ResourceUsage.Staging,
                CPUAccessFlags = CpuAccessFlags.Read,
            });

        _d2dFactory = D2D1.D2D1CreateFactory<ID2D1Factory1>(D2DFactoryType.SingleThreaded);
        using (var dxgiDevice = _device.QueryInterface<IDXGIDevice>())
            _d2dDevice = _d2dFactory.CreateDevice(dxgiDevice);
        _dc = _d2dDevice.CreateDeviceContext(DeviceContextOptions.None);
        _dc.TextAntialiasMode = Vortice.Direct2D1.TextAntialiasMode.Grayscale;
        _dc.AntialiasMode = AntialiasMode.PerPrimitive;
        using (var surface = _renderTex.QueryInterface<IDXGISurface>())
        {
            var props = new BitmapProperties1(new DCommonPixelFormat(Format.B8G8R8A8_UNorm, DCommonAlphaMode.Ignore),
                96, 96, BitmapOptions.Target | BitmapOptions.CannotDraw);
            _target = _dc.CreateBitmapFromDxgiSurface(surface, props);
        }

        _pillBg = _dc.CreateSolidColorBrush(new Color4(1f, 0xd2 / 255f, 0x3f / 255f, 1f));
        _pillText = _dc.CreateSolidColorBrush(new Color4(0x14 / 255f, 0x18 / 255f, 0x1f / 255f, 1f));
        _arrowBrush = _dc.CreateSolidColorBrush(new Color4(1f, 1f, 1f, 1f));
        _textBrush = _dc.CreateSolidColorBrush(new Color4(1f, 1f, 1f, 1f));
        _arrow = _d2dFactory.CreatePathGeometry();
        using (var sink = _arrow.Open())
        {
            const float s = 68f / 24f; // same arrow as the prompter (NativeOutput)
            sink.BeginFigure(new Vector2(4 * s, 4 * s), FigureBegin.Filled);
            sink.AddLine(new Vector2(20 * s, 12 * s));
            sink.AddLine(new Vector2(4 * s, 20 * s));
            sink.EndFigure(FigureEnd.Closed);
            sink.Close();
        }
        _scene = new TextScene(DWrite.DWriteCreateFactory<IDWriteFactory>(DWriteFactoryType.Shared));
        _activeScene = null;
    }

    private void ReleaseDevice()
    {
        _scene?.Dispose(); _scene = null;
        _arrow?.Dispose(); _arrow = null;
        _textBrush?.Dispose(); _pillBg?.Dispose(); _pillText?.Dispose(); _arrowBrush?.Dispose();
        _textBrush = _pillBg = _pillText = _arrowBrush = null;
        if (_dc != null) _dc.Target = null;
        _target?.Dispose(); _target = null;
        _dc?.Dispose(); _dc = null;
        _d2dDevice?.Dispose(); _d2dDevice = null;
        _d2dFactory?.Dispose(); _d2dFactory = null;
        for (var i = 0; i < Staging; i++) { _staging[i]?.Dispose(); _staging[i] = null; }
        _renderTex?.Dispose(); _renderTex = null;
        _context?.ClearState(); _context?.Dispose(); _context = null;
        _device?.Dispose(); _device = null;
    }

    private void Loop()
    {
        var freq = (double)Stopwatch.Frequency;
        var period = (double)Config.RateD / Config.RateN;          // seconds
        var periodQpc = period * freq;
        var timer = CreateWaitableTimerExW(IntPtr.Zero, null, CreateWaitableTimerHighResolution, TimerAllAccess);
        if (timer == IntPtr.Zero) timer = CreateWaitableTimerExW(IntPtr.Zero, null, 0, TimerAllAccess);
        try
        {
            var t0 = Stopwatch.GetTimestamp();
            long k = 0, sent = 0;
            var statStart = t0;
            double pos = 0;
            var havePos = false;

            while (!_stop)
            {
                // Picture k is due at t0 + k·period: absolute schedule, no drift.
                var due = t0 + (long)(k * periodQpc);
                var now = Stopwatch.GetTimestamp();
                if (now - due > 2 * periodQpc)
                {
                    // Fell behind (GPU busy, sender blocked): skip to the present.
                    var skip = (long)((now - due) / periodQpc);
                    k += skip;
                    Interlocked.Add(ref _dropped, skip);
                    continue;
                }
                if (due > now)
                {
                    var wait100ns = (long)((due - now) * 1e7 / freq);
                    if (wait100ns > 5000 && timer != IntPtr.Zero)
                    {
                        var rel = -(wait100ns - 5000); // wake 0.5 ms early, spin the rest
                        SetWaitableTimer(timer, ref rel, 0, IntPtr.Zero, IntPtr.Zero, false);
                        WaitForSingleObject(timer, 1000);
                    }
                    while (Stopwatch.GetTimestamp() < due) Thread.SpinWait(50);
                }

                // Position at this picture's instant.
                var m = _source.CurrentMotion;
                if (m.Playing && havePos)
                {
                    var target = m.Scroll + m.Speed * (due - m.Qpc) / freq;
                    target = Math.Min(target, m.End);
                    pos = Math.Min(pos + m.Speed * period, m.End);
                    var err = target - pos;
                    if (Math.Abs(err) > Math.Max(8, 3 * m.Speed * period)) pos = target; // jump
                    else pos += 0.1 * err;
                }
                else
                {
                    pos = m.Scroll;
                    havePos = m.StageW > 0;
                }

                Draw(m, pos);

                // Copy into staging slot k, send the one from two pictures ago.
                var slot = (int)(k % Staging);
                _context!.CopyResource(_staging[slot]!, _renderTex!);
                _stagingTs[slot] = (long)(k * period * 1e7);
                if (k >= Staging - 1)
                {
                    var old = (int)((k - (Staging - 1)) % Staging);
                    var map = _context.Map(_staging[old]!, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
                    try
                    {
                        _sender!.Send(map.DataPointer, _w, _h, (int)map.RowPitch, Config.RateN, Config.RateD, _stagingTs[old]);
                    }
                    finally { _context.Unmap(_staging[old]!, 0); }
                    sent++;
                }
                k++;

                var tNow = Stopwatch.GetTimestamp();
                if (tNow - statStart >= freq)
                {
                    Volatile.Write(ref _fps, sent * freq / (tNow - statStart));
                    _connections = _sender!.Connections;
                    sent = 0;
                    statStart = tNow;
                    _error = "";
                }
            }
        }
        finally
        {
            if (timer != IntPtr.Zero) CloseHandle(timer);
        }
    }

    private void Draw(NativeOutput.Motion m, double pos)
    {
        var dc = _dc!;
        var s = _source.LatestScene;
        dc.Target = _target;
        dc.BeginDraw();
        dc.Transform = Matrix3x2.Identity;
        dc.Clear(new Color4(0f, 0f, 0f, 1f));
        if (s != null && !s.Blanked && m.StageW > 0 && m.StageH > 0)
        {
            if (s.NeedsRelayout(_activeScene) || _layoutStageW != m.StageW)
            {
                _scene!.Build(s, m.StageW);
                _layoutStageW = m.StageW;
            }
            _activeScene = s;
            _textBrush!.Color = ParseColor(s.TextColor);

            var sw = m.StageW;
            var sh = m.StageH;
            var M = StageToOutput(s, sw, sh);
            dc.Transform = M;
            _scene!.Draw(dc, _textBrush, _pillBg!, _pillText!, (float)(sh - pos), sh, DrawTextOptions.NoSnap);
            var arrowTop = MathF.Round(sh * NativeOutput.Motion.ReadingLine - 34f);
            dc.Transform = Matrix3x2.CreateTranslation(20f, arrowTop) * M;
            dc.FillGeometry(_arrow!, _arrowBrush!);
        }
        dc.EndDraw().CheckError();
    }

    /// <summary>Stage (upright text frame) → output frame: optionally the
    /// prompter's rotation/mirror, then scaled to fit and centred.</summary>
    private Matrix3x2 StageToOutput(SceneSettings s, float sw, float sh)
    {
        var orient = Matrix3x2.Identity;
        float bw = sw, bh = sh;
        if (Config.LikePrompter)
        {
            var (cos, sin) = s.Rotate switch { 90 => (0f, 1f), 180 => (-1f, 0f), 270 => (0f, -1f), _ => (1f, 0f) };
            var rot = new Matrix3x2(cos, sin, -sin, cos, 0, 0);
            var flip = Matrix3x2.CreateScale(s.Mirror ? -1f : 1f, 1f);
            if (SceneSettings.IsSideways(s.Rotate)) (bw, bh) = (sh, sw);
            orient = Matrix3x2.CreateTranslation(-sw / 2f, -sh / 2f) * rot * flip * Matrix3x2.CreateTranslation(bw / 2f, bh / 2f);
        }
        var scale = Math.Min(_w / bw, _h / bh);
        return orient * Matrix3x2.CreateScale(scale)
               * Matrix3x2.CreateTranslation((_w - bw * scale) / 2f, (_h - bh * scale) / 2f);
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

    /// <summary>Asks the thread to stop and waits up to <paramref name="ms"/>.
    /// The sender is released by the thread itself when it ends; if it is
    /// stuck in the library, it is left alone (no destroy under a running send).</summary>
    public bool Stop(int ms)
    {
        _stop = true;
        return _thread.Join(ms);
    }

    public void Dispose()
    {
        if (!Stop(3000)) FrameStatsLog.WriteText($"net-output {Config.Describe()}: thread did not stop within 3 s");
    }

    // ---- Win32 ----
    private const uint CreateWaitableTimerHighResolution = 0x00000002;
    private const uint TimerAllAccess = 0x1F0003;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWaitableTimerExW(IntPtr attributes, string? name, uint flags, uint access);

    [DllImport("kernel32.dll")]
    private static extern bool SetWaitableTimer(IntPtr timer, ref long dueTime, int period, IntPtr completion, IntPtr arg, bool resume);

    [DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObject(IntPtr handle, uint ms);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);
}
