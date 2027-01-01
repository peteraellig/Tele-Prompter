namespace Teleprompter.Native;

/// <summary>
/// Everything that changes the *look* of the prompter picture (as opposed to
/// the scroll position, which only the render thread owns). Immutable: the
/// UI thread hands a new instance to <see cref="NativeOutput.SetScene"/>, the
/// render thread picks it up at the start of its next frame and rebuilds
/// the text layouts only if something layout-relevant actually changed.
/// Field meanings and defaults match PrompterState / the old display.js.
/// </summary>
public sealed record SceneSettings
{
    public string Text { get; init; } = "";
    public float FontSize { get; init; } = 80;
    /// <summary>"#rrggbb", as stored by the controller.</summary>
    public string TextColor { get; init; } = "#ffffff";
    /// <summary>10–100, a fraction of the 90 % maximum column width (see display.js).</summary>
    public int TextWidthPct { get; init; } = 80;
    /// <summary>"left" | "center" | "justify" | "right"</summary>
    public string TextAlign { get; init; } = "center";
    /// <summary>One of <see cref="FontFamilies"/>; anything else falls back to Arial.</summary>
    public string FontFamily { get; init; } = "Arial";
    public bool Mirror { get; init; }
    /// <summary>0, 90, 180 or 270.</summary>
    public int Rotate { get; init; }
    /// <summary>"black" | "ready"</summary>
    public string StartMode { get; init; } = "black";
    public bool ShowCuePill { get; init; } = true;
    public bool Blanked { get; init; }

    /// <summary>True if switching from <paramref name="other"/> to this needs
    /// new text layouts (not just a new colour or transform).</summary>
    public bool NeedsRelayout(SceneSettings? other) =>
        other == null
        || other.Text != Text
        || other.FontSize != FontSize
        || other.TextWidthPct != TextWidthPct
        || other.TextAlign != TextAlign
        || other.FontFamily != FontFamily
        || other.ShowCuePill != ShowCuePill
        || IsSideways(other.Rotate) != IsSideways(Rotate);

    public static bool IsSideways(int rotate) => rotate == 90 || rotate == 270;

    /// <summary>Fonts on offer (Peter 2026-12-06): all ship with Windows, so
    /// nothing has to be installed. Arial stays the default.</summary>
    public static readonly string[] FontFamilies = ["Arial", "Verdana", "Segoe UI", "Georgia"];

    public static string NormalizeFontFamily(string? family) =>
        Array.Find(FontFamilies, f => string.Equals(f, family, StringComparison.OrdinalIgnoreCase)) ?? "Arial";
}

/// <summary>How the render thread paces itself.</summary>
public enum ClockMode
{
    /// <summary>Wait on the swapchain's frame-latency waitable, Present(1).</summary>
    Swapchain,
    /// <summary>Additionally wait for the prompter output's own vertical
    /// blank (IDXGIOutput::WaitForVBlank), then Present(0).</summary>
    OutputVBlank,
}

/// <summary>Latest measurement, published by the render thread about twice
/// a second. Plain values only, safe to read from any thread.</summary>
public sealed record OutputStats
{
    public string Adapter { get; init; } = "";
    public string Output { get; init; } = "";
    public int Width { get; init; }
    public int Height { get; init; }
    /// <summary>Refresh rate Windows reports for the prompter monitor (exact, e.g. 59.940).</summary>
    public double MonitorHz { get; init; }
    /// <summary>Rate of the render loop itself (median wake-up interval).</summary>
    public double LoopHz { get; init; }
    /// <summary>95 % of loop intervals are this close to the median.</summary>
    public double JitterMs { get; init; }
    /// <summary>Rate measured from DXGI frame statistics (vblank counter / QPC), NaN if unavailable.</summary>
    public double SyncHz { get; init; } = double.NaN;
    /// <summary>Frames lost in the last window, from loop timing.</summary>
    public int LostFrames { get; init; }
    /// <summary>Since start (while playing): lost frames from loop timing / repeated frames from DXGI.</summary>
    public long TotalLost { get; init; }
    public long TotalRepeated { get; init; }
    /// <summary>Vblanks without a new picture in the last window, from DXGI statistics (-1 = unavailable).</summary>
    public int RepeatedFrames { get; init; } = -1;
    public double DrawMs { get; init; }
    /// <summary>Longest wait for the swapchain waitable in the last window.</summary>
    public double WaitMs { get; init; }
    /// <summary>Longest Present call in the last window.</summary>
    public double PresentMs { get; init; }
    /// <summary>How often the waitable did not signal within 100 ms.</summary>
    public int WaitTimeouts { get; init; }
    public double StepPx { get; init; }
    public double ScrollPx { get; init; }
    public bool Playing { get; init; }
    public bool Subpixel { get; init; }
    public ClockMode Clock { get; init; }
    public string? Error { get; init; }
}
