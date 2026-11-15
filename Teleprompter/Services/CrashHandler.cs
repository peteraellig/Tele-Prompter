namespace Teleprompter.Services;

/// <summary>
/// Last-resort net for exceptions that slip past every specific try/catch
/// in the app — logs to disk and tells the operator what happened instead
/// of the app just vanishing mid-broadcast. Registered once in Program.cs
/// against Application.ThreadException (recoverable — the message loop
/// keeps running afterwards) and AppDomain.UnhandledException (the process
/// is already going down by the time that fires; this only gets to log and
/// notify, not save it).
/// </summary>
public static class CrashHandler
{
    private static readonly string LogPath = Path.Combine(AppContext.BaseDirectory, "crash.log");

    public static void Report(Exception ex, bool canContinue)
    {
        TryLog(ex);

        var action = canContinue
            ? "Die Anwendung versucht weiterzulaufen."
            : "Die Anwendung wird beendet.";
        var message =
            $"Es ist ein unerwarteter Fehler aufgetreten:\n\n{ex.Message}\n\n" +
            $"{action}\nDetails wurden in crash.log gespeichert.";

        try
        {
            System.Windows.Forms.MessageBox.Show(
                message, "Teleprompter — Fehler",
                System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Error);
        }
        catch
        {
            // If even showing the dialog fails, there's nothing further to do.
        }
    }

    private static void TryLog(Exception ex)
    {
        try
        {
            File.AppendAllText(LogPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {ex}\n\n");
        }
        catch
        {
            // Logging is best-effort — a full disk or locked file shouldn't
            // block the crash dialog itself.
        }
    }
}
