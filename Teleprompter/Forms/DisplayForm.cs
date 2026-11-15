using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Microsoft.Win32;
using Teleprompter.Services;

namespace Teleprompter.Forms;

/// <summary>
/// The second-screen output window. Positioning follows the pattern proven
/// in "PiPo WEF HTML video Clean" (WinForms + WebView2, same idea): find a
/// non-primary monitor, set Bounds/FormBorderStyle/WindowState *before*
/// Show().
///
/// Deliberately does NOT use PiPo's Opacity=0→1 fade-in: that relies on
/// Windows' layered-window compositing (WS_EX_LAYERED), which fights with
/// WebView2's own compositor once content starts animating continuously
/// (the teleprompter's scroll) — it caused constant flicker on the real
/// window here, unlike the embedded preview iframe (a plain child of the
/// controller's WebView2, never layered) which stayed perfectly smooth.
/// BackColor=Black already covers the brief pre-navigation blank moment
/// well enough without it.
///
/// One deliberate change from PiPo: if only one monitor is detected, this
/// doesn't hard-exit — it opens on that single screen instead, so testing
/// without the HDMI converter attached still works.
/// </summary>
public class DisplayForm : Form
{
    private readonly AppHub _hub;
    private readonly WebView2 _webView = new();

    public Rectangle CurrentBounds => Bounds;

    public DisplayForm(AppHub hub)
    {
        _hub = hub;

        Text = "Prompter";
        StartPosition = FormStartPosition.Manual;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        BackColor = Color.Black;

        _webView.Dock = DockStyle.Fill;
        Controls.Add(_webView);

        PositionOnSecondScreen();

        Load += DisplayForm_Load;

        // Windows can silently snap a window's Bounds back to exactly match
        // a monitor whenever the display configuration changes (resolution,
        // refresh rate, a monitor re-detected) — which undoes the +1px
        // anti-tearing overhang below and brings the flicker straight back.
        // Re-applying our own Bounds whenever that happens keeps it fixed
        // through those changes instead of only once at startup.
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        if (!IsHandleCreated) return;
        BeginInvoke(() =>
        {
            PositionOnSecondScreen();
            // The controller's live-preview iframe caches this window's
            // size (see getDisplayBounds/refreshPreviewDims in
            // controller.js) — a resolution change here would otherwise
            // leave it stuck at the old aspect ratio.
            _hub.NotifyDisplayBoundsChanged();
        });
    }

    protected override void Dispose(bool disposing)
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        base.Dispose(disposing); // already disposes _webView via the Controls collection
    }

    private async void DisplayForm_Load(object? sender, EventArgs e)
    {
        // See ControllerForm_Load for why this is caught explicitly instead
        // of falling through to the app-wide handler — async void means
        // nothing else could catch it, and a missing WebView2 Runtime
        // should say so rather than just crashing.
        try
        {
            await _webView.EnsureCoreWebView2Async();
        }
        catch (Exception ex)
        {
            System.Windows.Forms.MessageBox.Show(
                "Die WebView2-Runtime konnte nicht gestartet werden. Bitte installiere die " +
                "„Microsoft Edge WebView2 Runtime“ (https://go.microsoft.com/fwlink/p/?LinkId=2124703) " +
                $"und starte die Anwendung neu.\n\n{ex.Message}",
                "Teleprompter — WebView2 fehlt",
                System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Error);
            return;
        }

        await Task.Delay(300); // same guard PiPo needed against a WebView2 init race condition

        // Served straight from the assembly's embedded wwwroot resources —
        // see EmbeddedWebResourceHandler for why.
        EmbeddedWebResourceHandler.Attach(_webView.CoreWebView2, "teleprompter-display.local");
        _webView.CoreWebView2.WebMessageReceived += (_, args) => _hub.HandleMessage(_webView, args.WebMessageAsJson);
        _webView.CoreWebView2.NavigationCompleted += (_, _) => _hub.RegisterDisplayView(_webView);
        _webView.CoreWebView2.Navigate("https://teleprompter-display.local/display.html");
    }

    private void PositionOnSecondScreen()
    {
        var screens = Screen.AllScreens;
        var target = screens.FirstOrDefault(s => !s.Primary) ?? Screen.PrimaryScreen!;

        // +1 px on each edge is deliberate: a borderless window whose
        // Bounds *exactly* match a monitor's resolution gets treated by
        // Windows as "exclusive fullscreen" and handed a fast-path
        // compositing mode (fullscreen optimizations / independent flip)
        // that isn't vsync-locked to normal desktop composition — that's
        // what caused the traveling horizontal tearing during the scroll
        // animation. One pixel of overhang (invisible — it just lands past
        // the edge of the screen) is enough to opt back into normal,
        // properly-composited windowed rendering.
        Bounds = new Rectangle(target.Bounds.X, target.Bounds.Y, target.Bounds.Width + 1, target.Bounds.Height + 1);
        WindowState = FormWindowState.Normal;
    }

    /// <summary>Re-show and re-position on the second screen — used both at
    /// startup and from the controller's "Anzeige zeigen" button, in case
    /// the window ever gets closed/moved or the monitor layout changes.</summary>
    public void ShowOnSecondScreen()
    {
        PositionOnSecondScreen();
        if (!Visible) Show();
        Activate();
    }
}
