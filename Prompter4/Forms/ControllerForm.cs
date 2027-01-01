using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Teleprompter.Services;

namespace Teleprompter.Forms;

public partial class ControllerForm : Form
{
    private readonly AppHub _hub;
    private readonly WebView2 _webView = new();
    private readonly PreviewHost _preview = new() { Visible = false };
    private ResolutionForm? _resolutionForm;

    /// <summary>Native child window the render thread draws the live preview into.</summary>
    public IntPtr PreviewHandle => _preview.Handle;

    public ControllerForm(AppHub hub)
    {
        _hub = hub;

        // Just the plain name — version/company are already shown in the
        // page header itself (AppInfo.Version/Company via getAppInfo), so
        // repeating them in the OS title bar too was pure duplication.
        Text = "Prompter4";

        // Explicit Bounds instead of WindowState=Maximized: on a
        // multi-monitor, mixed-DPI laptop, setting Maximized before the
        // window handle exists was landing at a stale/wrong size (still
        // only 50-66% of the real screen width) — reading the primary
        // screen's WorkingArea directly is unambiguous.
        var work = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1360, 860);
        StartPosition = FormStartPosition.Manual;
        Bounds = TestMode
            ? new Rectangle(SystemInformation.VirtualScreen.Right + 200, 0, 1880, 1060)
            : work;
        ShowInTaskbar = !TestMode;

        _webView.Dock = DockStyle.Fill;
        Controls.Add(_webView);
        // Above the WebView2 (sibling, front of the z-order): HTML can't be
        // drawn over a native window, so this covers the page's preview box.
        Controls.Add(_preview);
        _preview.BringToFront();
        _preview.Wheel += (delta, shift) => _hub.OnPreviewWheel(delta, shift);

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
            // Profile in ProgramData: the default (next to the exe) isn't
            // writable under C:\Program Files.
            _environment = await CoreWebView2Environment.CreateAsync(null, AppPaths.WebViewDir);
            await _webView.EnsureCoreWebView2Async(_environment);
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
        EmbeddedWebResourceHandler.Attach(_webView.CoreWebView2);
        _webView.CoreWebView2.NewWindowRequested += OnNewWindowRequested;
        _webView.CoreWebView2.ContextMenuRequested += OnContextMenuRequested;
        _webView.CoreWebView2.NavigationStarting += (_, _) => DropFloatingWindows();
        _webView.CoreWebView2.WebMessageReceived += (_, args) => _hub.HandleMessage(_webView, args.WebMessageAsJson);
        _webView.CoreWebView2.NavigationCompleted += (_, _) => _hub.RegisterControllerView(_webView);
        _webView.CoreWebView2.Navigate($"https://{EmbeddedWebResourceHandler.HostName}/controller.html");
    }

    /// <summary>Lays the native preview exactly over the page's preview box.
    /// Coordinates arrive in CSS pixels of the page; the WebView2 fills the
    /// form's client area, so × devicePixelRatio = client pixels.</summary>
    /// <returns>The preview's size in physical pixels (0×0 when hidden).</returns>
    public Size SetPreviewRect(double x, double y, double w, double h, double dpr)
    {
        if (w <= 0 || h <= 0 || dpr <= 0)
        {
            _preview.Visible = false;
            return Size.Empty;
        }
        var left = (int)Math.Round(x * dpr);
        var top = (int)Math.Round(y * dpr);
        var right = (int)Math.Round((x + w) * dpr);
        var bottom = (int)Math.Round((y + h) * dpr);
        var bounds = new Rectangle(_webView.Left + left, _webView.Top + top, Math.Max(1, right - left), Math.Max(1, bottom - top));
        if (_preview.Bounds != bounds) _preview.Bounds = bounds;
        if (!_preview.Visible) _preview.Visible = true;
        _preview.BringToFront();
        return bounds.Size;
    }

    /// <summary>Pointer over the preview: up/down arrows while the wheel
    /// scrolls the text, the normal arrow while it sets the speed.</summary>
    public void SetPreviewScrollable(bool scrollable)
    {
        if (!IsHandleCreated) return;
        BeginInvoke(() => _preview.Cursor = scrollable ? Cursors.NoMoveVert : Cursors.Default);
    }

    /// <summary>Opens (or re-focuses) the "2nd screen resolution" popup. Reuses
    /// a single instance instead of stacking a new one per click — closing
    /// clears the field via FormClosed so the next click knows to make a
    /// fresh one.</summary>
    public void ShowResolution(string title, string introText, string lang, Func<ResolutionForm.Monitor> find)
    {
        if (_resolutionForm is { IsDisposed: false })
        {
            _resolutionForm.Activate();
            return;
        }

        _resolutionForm = new ResolutionForm(title, introText, lang, find);
        _resolutionForm.FormClosed += (_, _) => _resolutionForm = null;
        _resolutionForm.Show(this);
    }
}

/// <summary>
/// Plain child window for the native live preview. WinForms never paints
/// it — the render thread's swapchain owns its pixels — and it ignores the
/// mouse like the old preview iframe (pointer-events: none).
/// </summary>
internal sealed class PreviewHost : Control
{
    private const int WmMouseActivate = 0x0021;
    private const int WmMouseWheel = 0x020A;
    private const int MaNoActivate = 3;

    /// <summary>Mouse wheel over the preview (Windows delta, positive =
    /// away from the user). The window doesn't let the wheel fall through
    /// any more: below it lies the WebView2 host, and the page itself runs
    /// in another process, so a "transparent" preview swallowed the wheel.
    /// AppHub gets it instead; the second value says whether Shift is held.</summary>
    public event Action<int, bool>? Wheel;

    public PreviewHost()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.Opaque, true);
        // Never take the keyboard focus from the page (space, arrows, ...).
        SetStyle(ControlStyles.Selectable, false);
        BackColor = Color.Black;
        TabStop = false;
        Cursor = Cursors.NoMoveVert; // see SetPreviewScrollable
    }

    protected override void OnPaintBackground(PaintEventArgs e) { }
    protected override void OnPaint(PaintEventArgs e) { }

    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case WmMouseActivate:
                m.Result = MaNoActivate; // a click doesn't activate or focus anything
                return;
            case WmMouseWheel:
                Wheel?.Invoke((short)((m.WParam.ToInt64() >> 16) & 0xFFFF), (m.WParam.ToInt64() & 0x0004) != 0); // MK_SHIFT
                m.Result = IntPtr.Zero;
                return;
        }
        base.WndProc(ref m);
    }
}
