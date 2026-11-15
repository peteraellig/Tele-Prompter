using System.Runtime.InteropServices;
using Teleprompter.Forms;
using Teleprompter.Services;

namespace Teleprompter;

static class Program
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? lpClassName, string lpWindowName);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    private const int SwRestore = 9;

    [STAThread]
    static void Main()
    {
        // A second launch (double-click again, a stray ClickOnce
        // re-invoke, ...) would otherwise fight the first instance over
        // the HTTP API port and the Stream Deck/ShuttleXpress HID handles —
        // both of which only one process can actually hold. The GUID
        // suffix just keeps this mutex name from ever colliding with some
        // unrelated app's. Held for Main's whole lifetime via the `using`
        // (Application.Run blocks until shutdown), so it can't be
        // GC'd/released early.
        using var singleInstanceMutex = new Mutex(
            true, "Teleprompter-SingleInstance-b6e6a6a2-2f0b-4b8b-9b0e-9b6b9f0b6a2e", out var isNewInstance);
        if (!isNewInstance)
        {
            // Bring the already-running window forward instead of just
            // refusing to start — matches ControllerForm's window title.
            var existing = FindWindow(null, "Teleprompter");
            if (existing != IntPtr.Zero)
            {
                ShowWindow(existing, SwRestore);
                SetForegroundWindow(existing);
            }
            else
            {
                MessageBox.Show("Teleprompter läuft bereits.", "Teleprompter",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            return;
        }

        // Without these, one unexpected exception anywhere that isn't
        // already wrapped in its own try/catch takes the whole app down —
        // no message, nothing recoverable, which is a bad way for a live
        // broadcast tool to fail. This logs it and shows what happened
        // instead; UI-thread exceptions (by far the common case — anything
        // from an event handler) let the app keep running afterwards.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => CrashHandler.Report(e.Exception, canContinue: true);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            CrashHandler.Report(e.ExceptionObject as Exception ?? new Exception(e.ExceptionObject?.ToString() ?? "Unknown error"), canContinue: false);

        ApplicationConfiguration.Initialize();

        // Pulled straight back out of the exe's own resources (embedded via
        // <ApplicationIcon> in the csproj) rather than loaded from a loose
        // .ico file next to it, so there's nothing extra to keep in sync.
        var appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);

        var hub = new AppHub(AppContext.BaseDirectory);
        var display = new DisplayForm(hub);
        var controller = new ControllerForm(hub);
        hub.DisplayForm = display;
        hub.ControllerForm = controller;

        if (appIcon != null)
        {
            display.Icon = appIcon;
            controller.Icon = appIcon;
        }

        display.Show();
        Application.Run(controller);
        hub.Shutdown();
    }
}
