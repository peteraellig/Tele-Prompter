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
    static void Main(string[] args)
    {
        // No efficiency cores for the prompter (see Native/ProcessTuning.cs).
        Teleprompter.Native.NativeOutput.ProcessThrottleOff = Teleprompter.Native.ProcessTuning.ApplyToProcess();

        // Milestone-1 test bench: native output only (no controller, no
        // devices, no HTTP API), so it needs no single-instance guard.
        if (args.Contains("--nativetest", StringComparer.OrdinalIgnoreCase))
        {
            ApplicationConfiguration.Initialize();
            Application.Run(new NativeTestForm(args));
            return;
        }

        // --uitest <folder>: check the control page without disturbing
        // anything on this PC - own data folder, all windows beyond the
        // visible desktop and never activated, prompter output as a small
        // window instead of covering the prompter screen, no Stream Deck /
        // ShuttleXpress. Also runs beside a normal instance.
        var uiTestAt = Array.FindIndex(args, a => a.Equals("--uitest", StringComparison.OrdinalIgnoreCase));
        var uiTest = uiTestAt >= 0 && uiTestAt + 1 < args.Length;
        if (uiTest)
        {
            AppPaths.TestDir = Path.GetFullPath(args[uiTestAt + 1]);
            AppHub.DevicesDisabled = true;
            ControllerForm.TestMode = true;
            NativeOutputForm.TestMode = true;
        }

        // A second launch (double-click again, ...) would otherwise fight the first instance over
        // the HTTP API port and the Stream Deck/ShuttleXpress HID handles —
        // both of which only one process can actually hold. The GUID
        // suffix just keeps this mutex name from ever colliding with some
        // unrelated app's. Held for Main's whole lifetime via the `using`
        // (Application.Run blocks until shutdown), so it can't be
        // GC'd/released early.
        using var singleInstanceMutex = new Mutex(
            true, "Prompter4-SingleInstance-a12db2ce-cbb2-483f-940d-0c9627af474d" + (uiTest ? "-uitest" : ""), out var isNewInstance);
        if (!isNewInstance)
        {
            // Bring the already-running window forward instead of just
            // refusing to start — matches ControllerForm's window title.
            var existing = FindWindow(null, "Prompter4");
            if (existing != IntPtr.Zero)
            {
                ShowWindow(existing, SwRestore);
                SetForegroundWindow(existing);
            }
            else
            {
                MessageBox.Show("Prompter4 läuft bereits.", "Prompter4",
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

        // Measurement switches (see AGENTS.md): --nopreview, --minimized.
        AppHub.PreviewDisabled = args.Contains("--nopreview", StringComparer.OrdinalIgnoreCase);
        var startMinimized = args.Contains("--minimized", StringComparer.OrdinalIgnoreCase);

        AppPaths.Prepare();
        var hub = new AppHub(AppPaths.DataDir);
        var display = new NativeOutputForm();
        var controller = new ControllerForm(hub);
        hub.ControllerForm = controller;

        if (appIcon != null)
        {
            display.Icon = appIcon;
            controller.Icon = appIcon;
        }

        display.Show();
        hub.AttachNativeOutput(display);
        if (startMinimized) controller.Shown += (_, _) => controller.WindowState = FormWindowState.Minimized;
        Application.Run(controller);
        hub.Shutdown();
        display.Dispose(); // stops the render thread
    }
}
