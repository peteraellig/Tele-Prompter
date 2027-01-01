namespace Teleprompter.Services;

/// <summary>
/// Appends the native output's measurements (NativeOutput: start, errors,
/// one summary per playback run, never per frame, so the file stays small)
/// to frame-stats.log in AppPaths.DataDir. Each line also carries the
/// refresh rate Windows reports for the output monitor and the primary
/// monitor: if the measured rate matches the primary instead of the
/// output, the output is running on the wrong clock.
/// </summary>
public static class FrameStatsLog
{
    private static readonly string LogPath = Path.Combine(AppPaths.DataDir, "frame-stats.log");
    private const long MaxBytes = 1_000_000; // start over beyond ~1 MB

    public static void WriteText(string text)
    {
        try
        {
            var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {text} " +
                       $"output={DescribeMode(DisplayModeInfo.GetSecondMonitorDeviceName())} " +
                       $"primary={DescribeMode(Screen.PrimaryScreen?.DeviceName)}";

            var info = new FileInfo(LogPath);
            if (info.Exists && info.Length > MaxBytes) info.Delete();
            File.AppendAllText(LogPath, line + Environment.NewLine);
        }
        catch
        {
            // Diagnostics only — never let logging disturb the broadcast.
        }
    }

    private static string DescribeMode(string? deviceName)
    {
        if (deviceName == null) return "none";
        try
        {
            var m = DisplayModeInfo.GetCurrentMode(deviceName);
            return m == null ? $"{deviceName}:?" : $"{deviceName}:{m.Width}x{m.Height}@{m.Hz:0.000}Hz";
        }
        catch
        {
            return $"{deviceName}:?";
        }
    }
}
