using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Teleprompter.Services;

namespace Teleprompter.Forms;

public class ControllerForm : Form
{
    private readonly AppHub _hub;
    private readonly WebView2 _webView = new();
    private FlickerHelpForm? _flickerHelpForm;

    public ControllerForm(AppHub hub)
    {
        _hub = hub;

        // Just the plain name — version/company are already shown in the
        // page header itself (AppInfo.Version/Company via getAppInfo), so
        // repeating them in the OS title bar too was pure duplication.
        Text = "Teleprompter";

        // Explicit Bounds instead of WindowState=Maximized: on a
        // multi-monitor, mixed-DPI laptop, setting Maximized before the
        // window handle exists was landing at a stale/wrong size (still
        // only 50-66% of the real screen width) — reading the primary
        // screen's WorkingArea directly is unambiguous.
        var work = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1360, 860);
        StartPosition = FormStartPosition.Manual;
        Bounds = work;

        _webView.Dock = DockStyle.Fill;
        Controls.Add(_webView);

        Load += ControllerForm_Load;
    }

    private async void ControllerForm_Load(object? sender, EventArgs e)
    {
        // async void: nothing calls this, so nothing could catch an
        // exception thrown out of it — most notably if the WebView2
        // Runtime itself isn't installed/reachable on this machine
        // (WebView2RuntimeNotFoundException), which would otherwise take
        // the whole app down with no explanation. Caught explicitly here
        // instead of relying on the app-wide handler in Program.cs, so the
        // message can actually say what's wrong and how to fix it.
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
        // see EmbeddedWebResourceHandler for why (a physical-folder virtual
        // host mapping hit ERR_ACCESS_DENIED consistently).
        EmbeddedWebResourceHandler.Attach(_webView.CoreWebView2, "teleprompter-controller.local");
        _webView.CoreWebView2.WebMessageReceived += (_, args) => _hub.HandleMessage(_webView, args.WebMessageAsJson);
        _webView.CoreWebView2.NavigationCompleted += (_, _) => _hub.RegisterControllerView(_webView);
        _webView.CoreWebView2.Navigate("https://teleprompter-controller.local/controller.html");
    }

    /// <summary>Opens (or re-focuses) the "Flickering?" help popup. Reuses
    /// a single instance instead of stacking a new one per click — closing
    /// clears the field via FormClosed so the next click knows to make a
    /// fresh one.</summary>
    public void ShowFlickerHelp(string title, string introText, string modesHeader, string? deviceName, List<DisplayModeInfo.PreciseMode> modes, string lang)
    {
        if (_flickerHelpForm is { IsDisposed: false })
        {
            _flickerHelpForm.Activate();
            return;
        }

        _flickerHelpForm = new FlickerHelpForm(title, introText, modesHeader, deviceName, modes, lang);
        _flickerHelpForm.FormClosed += (_, _) => _flickerHelpForm = null;
        _flickerHelpForm.Show(this);
    }
}
