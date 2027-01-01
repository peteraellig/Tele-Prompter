using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Teleprompter.Services;

/// <summary>
/// Notes about newer versions. fastvideo-update.exe (Z:\Projects\fastvideo_updater)
/// does the work: it looks at fastvideo.ch shortly after the start and then once
/// a day, and asks in a floating window of its own. It reports "Update={json}" on
/// stdout, "show" opens its window, and it ends together with this program.
/// Nothing is loaded or installed without a click there. Without internet, without
/// the version file or without the exe nothing happens at all.
/// </summary>
public sealed class Updater(Action<string> changed, Action leave)
{
    private const string VersionFile = "https://fastvideo.ch/updates/prompter4/windows/update.json";

    /// <summary>Version file on a web server of this PC (http://127.0.0.1:port/...), for tests.</summary>
    private static readonly string? TestFile = Environment.GetEnvironmentVariable("PROMPTER4_UPDATE_TEST");

    private Process? _process;

    /// <summary>The newer version, or empty.</summary>
    public string Version { get; private set; } = "";

    /// <summary>UI thread. Called with the language of the page at the start and
    /// whenever it changes: the first call starts the program.</summary>
    public void SetLanguage(string lang)
    {
        var note = lang == "en"
            ? "The prompter stops and is closed for the setup. Save your text first."
            : "Der Prompter stoppt und wird für das Setup geschlossen. Text vorher speichern.";
        if (_process == null) Start(lang, note);
        else
        {
            Tell("lang " + lang);
            Tell("note " + note);
        }
    }

    private void Start(string lang, string note)
    {
        var exe = Path.Combine(AppContext.BaseDirectory, "fastvideo-update.exe");
        if (!File.Exists(exe) || (AppPaths.TestDir != null && TestFile == null)) return;
        var ui = SynchronizationContext.Current!;
        var start = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        string[] arguments =
        [
            "-program", "prompter4", "-name", "Prompter4", "-version", AppInfo.Version, "-file", TestFile ?? VersionFile,
            "-lang", lang, "-note", note, "-icon", Environment.ProcessPath ?? "", "-config", Path.Combine(AppPaths.DataDir, "update.json"),
        ];
        foreach (var argument in arguments) start.ArgumentList.Add(argument);

        var process = new Process { StartInfo = start };
        process.OutputDataReceived += (_, e) => { if (e.Data is { } line) ui.Post(_ => OnLine(line), null); };
        process.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) FrameStatsLog.WriteText("update: " + e.Data); };
        try
        {
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            _process = process;
        }
        catch (Exception ex)
        {
            // The prompter works without it.
            FrameStatsLog.WriteText("update: " + ex.Message);
        }
    }

    private void OnLine(string line)
    {
        if (!line.StartsWith("Update=", StringComparison.Ordinal)) return;
        try
        {
            using var json = JsonDocument.Parse(line["Update=".Length..]);
            var state = json.RootElement;
            var version = state.GetProperty("available").GetBoolean() ? state.GetProperty("version").GetString() ?? "" : "";
            if (version != Version) changed(Version = version);
            if (state.GetProperty("phase").GetString() == "leaving") leave();
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            FrameStatsLog.WriteText("update: " + ex.Message);
        }
    }

    public void Show() => Tell("show");

    private void Tell(string line)
    {
        try
        {
            _process?.StandardInput.WriteLine(line);
            _process?.StandardInput.Flush();
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException) { } // it has ended
    }
}
