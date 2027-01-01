using Microsoft.Win32;
using Teleprompter.Native;

namespace Teleprompter.Forms;

/// <summary>
/// Borderless window exactly covering the prompter monitor, hosting the
/// <see cref="NativeOutput"/> swapchain. WinForms never paints it (the
/// swapchain owns every pixel) and the mouse cursor is hidden over it.
///
/// Deliberately exactly the monitor's size — unlike Prompter2's +1 px
/// overhang: a flip-model swapchain covering a whole monitor is what lets
/// Windows flip it straight to that screen ("independent flip"), which ties
/// presentation to the prompter monitor's own refresh. The tearing that the
/// overhang worked around came from the old non-flip WebView2 path.
/// </summary>
public sealed class NativeOutputForm : Form
{
    private const int WmSetCursor = 0x0020;
    private const int WmEraseBkgnd = 0x0014;

    public NativeOutput? Output { get; private set; }

    /// <summary>Raised (UI thread) after the prompter monitor's size or identity changed.</summary>
    public event Action? ScreenChanged;

    public Rectangle CurrentBounds => Bounds;

    /// <summary>The controller's "show display" button: back onto the prompter monitor.</summary>
    public void ShowOnSecondScreen()
    {
        TargetScreen = PickScreen();
        Bounds = OutputBounds(TargetScreen);
        if (!Visible) Show();
    }

    /// <summary>--uitest: small, beyond the visible desktop, never activated.</summary>
    public static bool TestMode { get; set; }

    protected override bool ShowWithoutActivation => TestMode;

    private static Rectangle OutputBounds(Screen screen) => TestMode
        ? new Rectangle(SystemInformation.VirtualScreen.Right + 200, SystemInformation.VirtualScreen.Bottom + 200, 1920, 1080)
        : screen.Bounds;

    public Screen TargetScreen { get; private set; }

    public NativeOutputForm()
    {
        Text = "Prompter4 Ausgabe";
        StartPosition = FormStartPosition.Manual;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        BackColor = Color.Black;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.Opaque, true);

        TargetScreen = PickScreen();
        Bounds = OutputBounds(TargetScreen);
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

    /// <summary>Test only (--screen primary): put the output on the main screen.</summary>
    public static bool ForcePrimary { get; set; }

    private static Screen PickScreen() =>
        (ForcePrimary ? null : Screen.AllScreens.FirstOrDefault(s => !s.Primary)) ?? Screen.PrimaryScreen!;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Output = new NativeOutput(Handle, TargetScreen.DeviceName, ClientSize.Width, ClientSize.Height);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Output?.Resize(ClientSize.Width, ClientSize.Height);
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        if (!IsHandleCreated) return;
        BeginInvoke(() =>
        {
            var screen = PickScreen();
            TargetScreen = screen;
            Bounds = OutputBounds(screen);
            // Resolution, refresh rate or which monitor is the prompter may
            // all have changed: find the output again (and its exact Hz).
            Output?.Reinitialize(screen.DeviceName);
            ScreenChanged?.Invoke();
        });
    }

    protected override void OnPaintBackground(PaintEventArgs e) { }
    protected override void OnPaint(PaintEventArgs e) { }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmSetCursor && (m.LParam.ToInt64() & 0xFFFF) == 1 /* HTCLIENT */)
        {
            Cursor.Current = null;
            m.Result = 1;
            return;
        }
        if (m.Msg == WmEraseBkgnd) { m.Result = 1; return; }
        base.WndProc(ref m);
    }

    protected override void Dispose(bool disposing)
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        if (disposing) Output?.Dispose();
        base.Dispose(disposing);
    }
}
