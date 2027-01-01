using System.Diagnostics;
using System.Numerics;
using Vortice.Direct2D1;
using Vortice.Direct3D11;
using Vortice.DirectWrite;
using Vortice.DXGI;
using Vortice.Mathematics;
using DCommonAlphaMode = Vortice.DCommon.AlphaMode;
using DCommonPixelFormat = Vortice.DCommon.PixelFormat;
using FontStyle = Vortice.DirectWrite.FontStyle;

namespace Teleprompter.Native;

/// <summary>
/// The live preview in the controller window: a second swapchain on the
/// same GPU device, in a native child window laid over the page's preview
/// box. Each frame it gets the very same scene picture the prompter gets —
/// scaled down, never mirrored, never rotated (at 90/270 the picture is
/// portrait-shaped and upright, because that is how the text wraps on the
/// prompter). So the operator sees exactly the prompter's line breaks and
/// position, at the prompter's frame rate.
///
/// The prompter must never wait for the preview. Measured 2026-12-06: while
/// the controller screen's compositor was busy (WebView2 redrawing during
/// speed changes) or the window was minimized, the preview's buffers were
/// not released, D2D drew into a buffer still in use, and the GPU — one
/// queue for both swapchains — held back the prompter frame too (up to 27
/// lost frames in 30 s). So the preview has its own frame-latency waitable
/// and is only drawn when it signals *right now* (timeout 0) that a buffer
/// is free; otherwise this one preview picture is skipped. Nothing is drawn
/// at all while the controller window is minimized.
///
/// The "prompter blanked" warning is drawn here too (HTML can't sit on top
/// of a native window): yellow/dark stripes plus text, blinking like the old
/// CSS banner — recognisable without relying on colour.
///
/// Render thread only.
/// </summary>
internal sealed class PreviewSurface : IDisposable
{
    private const uint DxgiErrorWasStillDrawing = 0x887A000A;

    // The preview is shown on the controller monitor, whose vblank is not in
    // step with the prompter's (same 50 Hz, different clock). With Present(0)
    // DWM kept only the newest picture per vblank: two arriving within one
    // refresh dropped one, the next refresh repeated → visible stutter (Peter
    // on .102, 2026-12-06). Present(1) queues: every picture is shown exactly
    // once, in order; one picture in reserve absorbs the phase difference.
    private const uint PreviewBuffers = 3;
    private const uint PreviewLatency = 2;

    private IntPtr _hwnd;
    private IntPtr _waitable;

    /// <summary>Preview pictures skipped because no buffer was free (or the window was minimized).</summary>
    public long Skipped { get; private set; }
    private IDXGISwapChain1? _swap;
    private ID2D1Bitmap1? _target;
    private int _width, _height;
    private ID2D1SolidColorBrush? _yellow, _dark, _white, _black;
    private ID2D1StrokeStyle? _flatStroke;
    private IDWriteTextFormat? _bannerFormat;
    private float _formatDpr;
    private bool _drawnThisFrame;

    public bool Ready => _swap != null && _target != null;

    /// <summary>Creates/resizes the swapchain as needed. hwnd = 0 or size 0 → no preview.</summary>
    public void Ensure(IDXGIFactory2 factory, ID3D11Device device, ID2D1DeviceContext dc, ID2D1Factory1 d2dFactory,
                       IntPtr hwnd, int width, int height)
    {
        if (hwnd == IntPtr.Zero || width <= 0 || height <= 0)
        {
            ReleaseSwap(dc);
            _hwnd = IntPtr.Zero;
            return;
        }

        if (_swap != null && hwnd != _hwnd) ReleaseSwap(dc);
        _hwnd = hwnd;

        if (_swap == null)
        {
            var desc = new SwapChainDescription1
            {
                Width = (uint)width,
                Height = (uint)height,
                Format = Format.B8G8R8A8_UNorm,
                BufferCount = PreviewBuffers,
                BufferUsage = Usage.RenderTargetOutput,
                SampleDescription = new SampleDescription(1, 0),
                Scaling = Scaling.Stretch,
                SwapEffect = SwapEffect.FlipDiscard,
                AlphaMode = Vortice.DXGI.AlphaMode.Ignore,
                Flags = SwapChainFlags.FrameLatencyWaitableObject,
            };
            _swap = factory.CreateSwapChainForHwnd(device, hwnd, desc, null, null);
            using (var sc2 = _swap.QueryInterface<IDXGISwapChain2>())
            {
                sc2.MaximumFrameLatency = PreviewLatency;
                _waitable = sc2.FrameLatencyWaitableObject;
            }
            _width = width;
            _height = height;
            CreateTarget(dc);
        }
        else if (width != _width || height != _height)
        {
            // The shared D2D context may still target our buffer (Draw leaves it
            // there); a referenced buffer makes ResizeBuffers fail with InvalidCall.
            dc.Target = null;
            _target?.Dispose();
            _target = null;
            _swap.ResizeBuffers(PreviewBuffers, (uint)width, (uint)height, Format.Unknown, SwapChainFlags.FrameLatencyWaitableObject).CheckError();
            _width = width;
            _height = height;
            CreateTarget(dc);
        }

        _yellow ??= dc.CreateSolidColorBrush(new Color4(1f, 0xd4 / 255f, 0f, 1f));
        _dark ??= dc.CreateSolidColorBrush(new Color4(0x1a / 255f, 0x1a / 255f, 0x1a / 255f, 1f));
        _white ??= dc.CreateSolidColorBrush(new Color4(1f, 1f, 1f, 1f));
        _black ??= dc.CreateSolidColorBrush(new Color4(0f, 0f, 0f, 1f));
        _flatStroke ??= d2dFactory.CreateStrokeStyle(new StrokeStyleProperties { StartCap = CapStyle.Flat, EndCap = CapStyle.Flat });
    }

    private void CreateTarget(ID2D1DeviceContext dc)
    {
        using var surface = _swap!.GetBuffer<IDXGISurface>(0);
        var props = new BitmapProperties1(new DCommonPixelFormat(Format.B8G8R8A8_UNorm, DCommonAlphaMode.Ignore),
            96, 96, BitmapOptions.Target | BitmapOptions.CannotDraw);
        _target = dc.CreateBitmapFromDxgiSurface(surface, props);
    }

    /// <summary>Draws into the preview (inside the caller's BeginDraw/EndDraw).</summary>
    public void Draw(ID2D1DeviceContext dc, IDWriteFactory dw, ID2D1Bitmap1 scene, float stageW, float stageH,
                     bool blanked, string blankText, float dpr)
    {
        _drawnThisFrame = false;
        if (!Ready) return;
        if (IsIconic(GetAncestor(_hwnd, GaRoot)) || !IsWindowVisible(_hwnd)) { Skipped++; return; }
        if (WaitForSingleObjectEx(_waitable, 0, false) != 0) { Skipped++; return; } // no free buffer now

        dc.Target = _target;
        dc.Transform = Matrix3x2.Identity;
        dc.Clear(new Color4(0f, 0f, 0f, 1f));

        // Fit the whole stage into the box, centred, aspect kept.
        var scale = Math.Min(_width / stageW, _height / stageH);
        var w = MathF.Round(stageW * scale);
        var h = MathF.Round(stageH * scale);
        var x = MathF.Floor((_width - w) / 2f);
        var y = MathF.Floor((_height - h) / 2f);
        dc.DrawBitmap(scene, new Rect(x, y, w, h), 1f, InterpolationMode.HighQualityCubic, null, null);

        if (blanked) DrawBlankBanner(dc, dw, blankText, dpr);
        _drawnThisFrame = true;
    }

    private void DrawBlankBanner(ID2D1DeviceContext dc, IDWriteFactory dw, string text, float dpr)
    {
        // Blink like the CSS version: 1 s period, second half at 45 %.
        var bright = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency % 1.0 < 0.5;
        var opacity = bright ? 1f : 0.45f;
        foreach (var b in new[] { _yellow!, _dark!, _white!, _black! }) b.Opacity = opacity;

        var bannerH = MathF.Round(46f * dpr);
        var band = new Rect(0, 0, _width, bannerH);
        dc.PushAxisAlignedClip(band, AntialiasMode.Aliased);
        dc.FillRectangle(band, _dark!);
        // 45° stripes, 12 px wide (CSS: repeating-linear-gradient 12 px / 12 px).
        var stripe = 12f * dpr;
        var period = stripe * 2f * MathF.Sqrt(2f);
        for (var sx = -bannerH; sx < _width + bannerH; sx += period)
            dc.DrawLine(new Vector2(sx, bannerH), new Vector2(sx + bannerH, 0), _yellow!, stripe, _flatStroke);

        if (!string.IsNullOrWhiteSpace(text))
        {
            if (_bannerFormat == null || Math.Abs(_formatDpr - dpr) > 0.01f)
            {
                _bannerFormat?.Dispose();
                _bannerFormat = dw.CreateTextFormat("Arial", null, FontWeight.Black, FontStyle.Normal, FontStretch.Normal, 28f * dpr, "de-ch");
                _bannerFormat.TextAlignment = TextAlignment.Center;
                _bannerFormat.ParagraphAlignment = ParagraphAlignment.Center;
                _bannerFormat.WordWrapping = WordWrapping.NoWrap;
                _formatDpr = dpr;
            }
            using var layout = dw.CreateTextLayout(text, _bannerFormat, _width, bannerH);
            // Dark text with a light outline — readable on both stripe colours.
            var o = MathF.Max(1f, 1.5f * dpr);
            foreach (var (dx, dy) in new[] { (-o, 0f), (o, 0f), (0f, -o), (0f, o), (-o, -o), (o, o), (-o, o), (o, -o) })
                dc.DrawTextLayout(new Vector2(dx, dy), layout, _white!);
            dc.DrawTextLayout(Vector2.Zero, layout, _black!);
        }
        dc.PopAxisAlignedClip();
    }

    /// <summary>Hands the picture to the compositor without ever blocking the render thread.</summary>
    public void Present()
    {
        if (!_drawnThisFrame || _swap == null) return;
        // Sync interval 1 = queued, one picture per controller-monitor vblank
        // (see PreviewBuffers); DoNotWait keeps the render thread from ever blocking.
        var hr = _swap.Present(1, PresentFlags.DoNotWait);
        if ((uint)hr.Code == DxgiErrorWasStillDrawing) { StillDrawing++; return; } // compositor busy: skip this picture
        hr.CheckError();
        Presented++;
    }

    /// <summary>Pictures handed to DWM / refused with WAS_STILL_DRAWING (diagnostics).</summary>
    public long Presented { get; private set; }
    public long StillDrawing { get; private set; }

    /// <summary>DXGI counters of the preview swapchain: pictures actually shown
    /// and vblanks of the controller monitor. False if not available.</summary>
    public bool TryGetDisplayCounters(out long shown, out long refreshes)
    {
        shown = refreshes = 0;
        if (_swap == null) return false;
        if (!_swap.GetFrameStatistics(out var fs).Success || fs.SyncRefreshCount == 0) return false;
        shown = fs.PresentCount;
        refreshes = fs.SyncRefreshCount;
        return true;
    }

    private void ReleaseSwap(ID2D1DeviceContext? dc)
    {
        // The context may still point at our target; every frame sets its
        // target again anyway, so just let go of it.
        if (dc != null) dc.Target = null;
        _target?.Dispose();
        _target = null;
        _swap?.Dispose(); // the waitable belongs to the swapchain
        _swap = null;
        _waitable = IntPtr.Zero;
    }

    public void Release(ID2D1DeviceContext? dc)
    {
        ReleaseSwap(dc);
        _yellow?.Dispose(); _dark?.Dispose(); _white?.Dispose(); _black?.Dispose();
        _yellow = _dark = _white = _black = null;
        _flatStroke?.Dispose(); _flatStroke = null;
        _bannerFormat?.Dispose(); _bannerFormat = null;
    }

    public void Dispose() => Release(null);

    private const uint GaRoot = 2;

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObjectEx(IntPtr handle, uint milliseconds, bool alertable);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hwnd);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hwnd);
}
