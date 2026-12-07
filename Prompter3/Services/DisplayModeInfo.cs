using Vortice.DXGI;
using WindowsDisplayAPI.DisplayConfig;

namespace Teleprompter.Services;

/// <summary>
/// Reads and applies the second monitor's resolution/refresh-rate modes
/// with full fractional precision (59.94 Hz vs 59.96 Hz vs 60.02 Hz, etc.)
/// — the distinction that actually mattered for the second-monitor scroll
/// stutter this feature was built for (see the conversation history).
///
/// Two separate Windows API generations are involved, because neither one
/// alone can both read AND set fractional rates:
///   - Reading: Vortice.DXGI's IDXGIOutput.GetDisplayModeList — the modern
///     Settings app's own source for the same fractional values.
///   - Applying: WindowsDisplayAPI (a wrapper around the Windows CCD /
///     SetDisplayConfig API) — the classic ChangeDisplaySettingsEx/DEVMODE
///     API used for enumeration in the first prototype of this feature can
///     only *request* a whole-number Hz, so it can't reliably select one
///     specific fractional variant.
/// </summary>
public static class DisplayModeInfo
{
    public record PreciseMode(int Width, int Height, ulong Millihertz)
    {
        public double Hz => Millihertz / 1000.0;
    }

    /// <summary>The Win32 device name (e.g. "\\.\DISPLAY2") of whichever
    /// screen isn't the primary — the same one DisplayForm positions
    /// itself on. Null if only one screen is attached.</summary>
    public static string? GetSecondMonitorDeviceName()
    {
        var screen = System.Windows.Forms.Screen.AllScreens.FirstOrDefault(s => !s.Primary);
        return screen?.DeviceName;
    }

    /// <summary>A human-friendly monitor name (from EDID via the CCD API),
    /// if Windows has one — null if not available (some monitors/drivers
    /// don't report one).</summary>
    public static string? GetFriendlyName(string deviceName)
    {
        var target = PathInfo.GetActivePaths()
            .FirstOrDefault(p => p.DisplaySource.DisplayName == deviceName)
            ?.TargetsInfo.FirstOrDefault()
            ?.DisplayTarget;
        return string.IsNullOrWhiteSpace(target?.FriendlyName) ? null : target.FriendlyName;
    }

    /// <returns>Every mode the GPU/driver reports as valid for <paramref
    /// name="deviceName"/>, with exact fractional refresh rates — widest
    /// resolution first, then by rate within each resolution. Legacy
    /// sub-VGA modes and anything with no usable rate are filtered out.</returns>
    public static List<PreciseMode> GetPreciseModes(string deviceName)
    {
        var seen = new HashSet<(int W, int H, ulong Mhz)>();
        var results = new List<PreciseMode>();

        using var factory = Vortice.DXGI.DXGI.CreateDXGIFactory1<IDXGIFactory1>();
        for (uint ai = 0; factory.EnumAdapters1(ai, out IDXGIAdapter1? adapter).Success; ai++)
        {
            if (adapter == null) continue;
            for (uint oi = 0; adapter.EnumOutputs(oi, out IDXGIOutput? output).Success; oi++)
            {
                if (output == null) continue;
                try
                {
                    if (!string.Equals(output.Description.DeviceName, deviceName, StringComparison.OrdinalIgnoreCase))
                        continue;

                    var modes = output.GetDisplayModeList(Format.R8G8B8A8_UNorm, DisplayModeEnumerationFlags.Interlaced);
                    foreach (var m in modes)
                    {
                        if (m.Width < 640 || m.RefreshRate.Denominator == 0) continue;
                        var millihertz = (ulong)Math.Round(m.RefreshRate.Numerator * 1000.0 / m.RefreshRate.Denominator);
                        if (millihertz == 0) continue;
                        if (seen.Add(((int)m.Width, (int)m.Height, millihertz)))
                            results.Add(new PreciseMode((int)m.Width, (int)m.Height, millihertz));
                    }
                }
                finally
                {
                    output.Dispose();
                }
            }
            adapter.Dispose();
        }

        return results.OrderByDescending(m => (long)m.Width * m.Height).ThenBy(m => m.Millihertz).ToList();
    }

    /// <summary>The mode <paramref name="deviceName"/> is actually running
    /// right now — captured before trying anything, so it can be restored
    /// exactly.</summary>
    public static PreciseMode? GetCurrentMode(string deviceName)
    {
        var path = PathInfo.GetActivePaths().FirstOrDefault(p => p.DisplaySource.DisplayName == deviceName);
        var target = path?.TargetsInfo.FirstOrDefault();
        if (path == null || target == null) return null;
        return new PreciseMode(path.Resolution.Width, path.Resolution.Height, target.FrequencyInMillihertz);
    }

    /// <summary>Applies <paramref name="mode"/> to <paramref
    /// name="deviceName"/> immediately. By default (<paramref
    /// name="saveToDatabase"/> false, used while just trying a mode) it
    /// isn't persisted — a plain revert call (or relaunch) undoes it,
    /// nothing gets written to the registry for a mode that turns out to
    /// be unusable. Pass true (the operator confirmed it via "Übernehmen")
    /// to save it to Windows' own display-configuration database, so it
    /// survives a reboot the same way a change made through Windows'
    /// own Settings app would.</summary>
    public static bool TryApplyMode(string deviceName, PreciseMode mode, bool saveToDatabase = false)
    {
        try
        {
            var paths = PathInfo.GetActivePaths();
            var index = Array.FindIndex(paths, p => p.DisplaySource.DisplayName == deviceName);
            if (index < 0) return false;

            var oldPath = paths[index];
            var oldTarget = oldPath.TargetsInfo.FirstOrDefault();
            if (oldTarget == null) return false;

            var newTarget = new PathTargetInfo(
                oldTarget.DisplayTarget,
                mode.Millihertz,
                oldTarget.ScanLineOrdering,
                oldTarget.Rotation,
                oldTarget.Scaling);

            paths[index] = new PathInfo(
                oldPath.DisplaySource,
                oldPath.Position,
                new System.Drawing.Size(mode.Width, mode.Height),
                oldPath.PixelFormat,
                [newTarget]);

            PathInfo.ApplyPathInfos(paths, allowChanges: true, saveToDatabase: saveToDatabase);
            return true;
        }
        catch
        {
            // A rejected/unsupported mode throws (PathChangeException) —
            // treated the same as "couldn't apply it" by the caller.
            return false;
        }
    }
}
