namespace Teleprompter.Services;

/// <summary>
/// Where Prompter4 keeps everything it writes: texts (documents\),
/// settings, frame-stats.log, crash.log and the WebView2 profile.
///
/// Always C:\ProgramData\Prompter4, never next to the exe: the installer
/// puts the program into C:\Program Files\Prompter4, where a normal user
/// may not write. The installer creates the folder writable for all users
/// of the PC; dev builds simply create it themselves.
/// </summary>
public static class AppPaths
{
    /// <summary>Other folder for a test run (--uitest, see Program.cs), so a
    /// test never touches the real texts and settings.</summary>
    public static string? TestDir { get; set; }

    public static string DataDir => TestDir ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Prompter4");

    public static string DocumentsDir => Path.Combine(DataDir, "documents");

    public static string WebViewDir => Path.Combine(DataDir, "WebView2");

    /// <summary>Creates the folder; on the very first start also takes over
    /// the texts a dev build kept next to its exe (older Prompter4 builds),
    /// so nothing written so far gets lost. Never overwrites.</summary>
    public static void Prepare()
    {
        try
        {
            Directory.CreateDirectory(DataDir);
            var oldDocs = Path.Combine(AppContext.BaseDirectory, "documents");
            if (Directory.Exists(DocumentsDir) || !Directory.Exists(oldDocs)) return;
            Directory.CreateDirectory(DocumentsDir);
            foreach (var file in Directory.GetFiles(oldDocs))
                File.Copy(file, Path.Combine(DocumentsDir, Path.GetFileName(file)), overwrite: false);
        }
        catch
        {
            // DocumentStore/the logs report their own errors later; a failed
            // copy of old texts must not stop the prompter from starting.
        }
    }
}
