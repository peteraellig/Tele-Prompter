using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Teleprompter.Services;

namespace Teleprompter.Forms;

// Floating windows and the "File" menu of the control page (Prompter4).
//
// Both are real Windows windows, not HTML: the live preview is a native
// window lying over the page, so HTML can never appear above it (Prompter3
// had to take the preview away while its help was open).
//
// The page opens a floating window with window.open("window.html", "p4-<key>").
// The new page runs in the same browser process and the same origin, so
// controller.js moves its panel (with all event handlers) over into it - the
// whole logic stays in one script. The host only provides the frame: created
// once, then shown and hidden, never destroyed before the program ends
// (closing it for good would take the moved panel with it).
public partial class ControllerForm
{
    private const string WindowNamePrefix = "p4-";
    private static readonly Color FloatBack = Color.FromArgb(0x24, 0x42, 0x6e);

    private CoreWebView2Environment? _environment;
    private readonly Dictionary<string, FloatingForm> _floating = new();
    private Dictionary<string, string> _floatingTitles = new();
    private ContextMenuStrip? _fileMenu;

    /// <summary>--uitest: beyond the visible desktop, never activated.</summary>
    public static bool TestMode { get; set; }

    protected override bool ShowWithoutActivation => TestMode;

    private async void OnNewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        e.Handled = true; // nothing but our own windows ever opens
        if (_environment == null || !e.Name.StartsWith(WindowNamePrefix, StringComparison.Ordinal)) return;
        var key = e.Name[WindowNamePrefix.Length..];
        var deferral = e.GetDeferral();
        try
        {
            var form = new FloatingForm(key) { Icon = Icon, Text = _floatingTitles.GetValueOrDefault(key, key) };
            form.Hidden += () =>
            {
                _hub.OnFloatingWindow(key, false);
                if (!TestMode) Activate();
            };
            await form.View.EnsureCoreWebView2Async(_environment);
            EmbeddedWebResourceHandler.Attach(form.View.CoreWebView2);
            form.View.CoreWebView2.NewWindowRequested += (_, a) => a.Handled = true;
            // Reloading (F5, context menu) would leave the moved panel
            // without its event handlers: the browser drops them together
            // with the old page.
            form.View.CoreWebView2.Settings.AreBrowserAcceleratorKeysEnabled = false;
            form.View.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
            if (_floating.Remove(key, out var old)) old.Dispose();
            _floating[key] = form;
            e.NewWindow = form.View.CoreWebView2;
        }
        catch (Exception ex)
        {
            // The prompter must go on without this window.
            CrashHandler.Report(ex, canContinue: true);
        }
        finally
        {
            deferral.Complete();
        }
    }

    /// <summary>The control page itself is loading (again): its panels start
    /// inside it once more, so windows filled by the old page must go.</summary>
    private void DropFloatingWindows()
    {
        foreach (var form in _floating.Values) form.Dispose();
        _floating.Clear();
    }

    /// <summary>Shows a floating window; size in CSS pixels, used the first
    /// time only (afterwards it stays where and how the operator left it).</summary>
    public void ShowFloating(string key, int width, int height, bool resizable)
    {
        if (!_floating.TryGetValue(key, out var form)) return;
        if (!form.Placed)
        {
            form.Placed = true;
            form.FormBorderStyle = resizable ? FormBorderStyle.Sizable : FormBorderStyle.FixedSingle;
            var scale = DeviceDpi / 96.0;
            // Over the text column on the left, each one a step further, so
            // the preview stays free until the operator moves a window there.
            var step = _floating.Values.Count(f => f.Placed) - 1;
            var at = PointToScreen(new Point((int)((30 + step * 34) * scale), (int)((130 + step * 34) * scale)));
            form.Location = at;
            var work = Screen.FromControl(this).WorkingArea;
            form.ClientSize = new Size((int)(width * scale), (int)(height * scale));
            if (!TestMode)
            {
                form.Height = Math.Min(form.Height, work.Height);
                form.Location = new Point(
                    Math.Max(work.Left, Math.Min(at.X, work.Right - form.Width)),
                    Math.Max(work.Top, Math.Min(at.Y, work.Bottom - form.Height)));
            }
        }
        if (!form.Visible) form.Show(this);
        if (!TestMode)
        {
            form.Activate();
            form.View.Focus();
        }
        _hub.OnFloatingWindow(key, true);
    }

    public void HideFloating(string key)
    {
        if (_floating.TryGetValue(key, out var form) && form.Visible) form.HideWindow();
    }

    public void SetFloatingTitles(Dictionary<string, string> titles)
    {
        _floatingTitles = titles;
        foreach (var (key, form) in _floating) form.Text = titles.GetValueOrDefault(key, key);
    }

    /// <summary>The "File" menu under its button (page coordinates).
    /// Completes with the id of the chosen entry, or null.</summary>
    public Task<object?> ShowFileMenu(double x, double y, double dpr, List<(string Id, string Label)> items)
    {
        CloseFileMenu();
        var result = new TaskCompletionSource<object?>();
        string? chosen = null;
        var menu = new ContextMenuStrip
        {
            ShowImageMargin = false,
            Renderer = new ToolStripProfessionalRenderer(new MenuColors()) { RoundedEdges = false },
            BackColor = FloatBack,
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 10.5f),
        };
        foreach (var (id, label) in items)
        {
            if (id == "-") { menu.Items.Add(new ToolStripSeparator()); continue; }
            var item = new ToolStripMenuItem(label) { ForeColor = Color.White, Padding = new Padding(4, 5, 4, 5) };
            item.Click += (_, _) => chosen = id;
            menu.Items.Add(item);
        }
        // Closed comes before Click: answer after both.
        menu.Closed += (_, _) => BeginInvoke(() =>
        {
            if (_fileMenu == menu) _fileMenu = null;
            result.TrySetResult(chosen);
            menu.Dispose();
        });
        _fileMenu = menu;
        menu.Show(this, new Point(_webView.Left + (int)Math.Round(x * dpr), _webView.Top + (int)Math.Round(y * dpr)));
        return result.Task;
    }

    /// <summary>Right click into the text box: our own menu with "Insert
    /// marker" on top, below it what the browser offers there (cut, copy,
    /// paste ...), carried out by the browser itself. Everywhere else its
    /// normal menu stays.</summary>
    private async void OnContextMenuRequested(object? sender, CoreWebView2ContextMenuRequestedEventArgs e)
    {
        if (!e.ContextMenuTarget.IsEditable) return;
        var deferral = e.GetDeferral();
        try
        {
            // The caption comes from the page's button (its language).
            var json = await _webView.CoreWebView2.ExecuteScriptAsync(
                "document.activeElement?.id === 'textArea' ? document.getElementById('markerBtn').textContent : ''");
            var caption = System.Text.Json.JsonSerializer.Deserialize<string>(json);
            if (string.IsNullOrEmpty(caption)) return;

            e.Handled = true;
            var items = new List<(string, string)> { ("marker", caption), ("-", "") };
            var commands = new Dictionary<string, int>();
            foreach (var item in e.MenuItems)
            {
                if (!item.IsEnabled || item.Name is not ("undo" or "redo" or "cut" or "copy" or "paste" or "selectAll")) continue;
                commands[item.Name] = item.CommandId;
                items.Add((item.Name, item.Label));
            }
            var chosen = await ShowFileMenu(e.Location.X, e.Location.Y, 1, items) as string;
            if (chosen == "marker") _hub.OnInsertMarker();
            else if (chosen != null && commands.TryGetValue(chosen, out var id)) e.SelectedCommandId = id;
        }
        catch (Exception ex)
        {
            CrashHandler.Report(ex, canContinue: true);
        }
        finally
        {
            deferral.Complete();
        }
    }

    private MarkerForm? _markerForm;

    /// <summary>Asks for name and number of a new marker. Not modal: the
    /// prompter must stay operable while the operator types.
    /// Completes with { name, number }, or null when cancelled.</summary>
    public Task<object?> ShowMarkerForm(Dictionary<string, string> texts)
    {
        if (_markerForm != null)
        {
            _markerForm.Activate();
            return Task.FromResult<object?>(null);
        }
        var result = new TaskCompletionSource<object?>();
        var form = _markerForm = new MarkerForm(this, texts);
        form.FormClosed += (_, _) =>
        {
            _markerForm = null;
            result.TrySetResult(form.Accepted ? new { name = form.MarkerName, number = form.Number } : null);
            if (!TestMode) { Activate(); _webView.Focus(); }
            form.Dispose();
        };
        form.Show(this);
        return result.Task;
    }

    private sealed class MarkerForm : Form
    {
        private readonly TextBox _name, _number;
        public bool Accepted { get; private set; }
        public string MarkerName => _name.Text;
        public string Number => _number.Text;

        public MarkerForm(Form owner, Dictionary<string, string> texts)
        {
            var scale = owner.DeviceDpi / 96.0;
            int Px(double v) => (int)Math.Round(v * scale);

            AutoScaleMode = AutoScaleMode.None;
            Text = texts["title"];
            Icon = owner.Icon;
            Font = new Font("Segoe UI", 11f);
            BackColor = FloatBack;
            ForeColor = Color.White;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MinimizeBox = MaximizeBox = ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            var width = Px(460);

            Label Caption(string text, int x, int y, int w)
            {
                var l = new Label { Text = text, UseMnemonic = false, AutoEllipsis = true, Bounds = new Rectangle(x, y, w, Px(24)) };
                Controls.Add(l);
                return l;
            }
            TextBox Box(string text, int max, int x, int w)
            {
                var b = new TextBox
                {
                    Text = text, MaxLength = max, BorderStyle = BorderStyle.FixedSingle, Location = new Point(x, Px(78)), Width = w,
                    BackColor = Color.FromArgb(0x15, 0x2c, 0x50), ForeColor = Color.White,
                };
                Controls.Add(b);
                return b;
            }

            Caption(texts["place"], Px(20), Px(16), width - Px(40)); // where it goes
            Caption(texts["nameLabel"], Px(20), Px(52), Px(300));
            Caption(texts["numberLabel"], Px(340), Px(52), Px(100));
            _name = Box("", 60, Px(20), Px(306));
            _number = Box(texts["number"], 12, Px(340), Px(100));

            Button Make(string caption, bool main, int x)
            {
                var b = new Button
                {
                    Text = caption, FlatStyle = FlatStyle.Flat, UseMnemonic = false, Bounds = new Rectangle(x, Px(128), Px(130), Px(38)),
                    // The one Enter presses: light with dark letters.
                    BackColor = main ? Color.FromArgb(0xe9, 0xf1, 0xff) : Color.FromArgb(0x15, 0x2c, 0x50),
                    ForeColor = main ? Color.FromArgb(0x10, 0x23, 0x3f) : Color.White,
                };
                b.FlatAppearance.BorderColor = Color.FromArgb(0x7f, 0xb0, 0xec);
                b.FlatAppearance.MouseOverBackColor = main ? Color.White : Color.FromArgb(0x31, 0x57, 0x8f);
                Controls.Add(b);
                return b;
            }
            var ok = Make(texts["ok"], true, width - Px(20) - Px(270));
            var cancel = Make(texts["cancel"], false, width - Px(20) - Px(130));
            ok.Click += (_, _) => { Accepted = true; Close(); };
            cancel.Click += (_, _) => Close();
            AcceptButton = ok;
            CancelButton = cancel;
            void Check() => ok.Enabled = (_name.Text + _number.Text).Trim().Length > 0;
            _name.TextChanged += (_, _) => Check();
            _number.TextChanged += (_, _) => Check();
            Check();

            ClientSize = new Size(width, Px(184));
            // Over the text column: the preview stays free.
            var at = owner.PointToScreen(new Point(Px(60), Px(180)));
            if (!TestMode)
            {
                var work = Screen.FromControl(owner).WorkingArea;
                at = new Point(Math.Max(work.Left, Math.Min(at.X, work.Right - Width)), Math.Max(work.Top, Math.Min(at.Y, work.Bottom - Height)));
            }
            Location = at;
        }

        protected override bool ShowWithoutActivation => TestMode;

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            _name.Select();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            FloatingForm.ColourFrame(Handle);
        }
    }

    /// <summary>Clicks into the page go to the browser process, so the menu
    /// doesn't notice them: the page says so instead.</summary>
    public void CloseFileMenu() => _fileMenu?.Close();

    /// <summary>A question or message of the page. A window of its own like the
    /// floating ones: the page's own confirm()/alert() lies under the native
    /// preview. Completes with true for <paramref name="ok"/>; without
    /// <paramref name="cancel"/> there is only one button.</summary>
    public Task<object?> ShowMessage(string text, string ok, string? cancel)
    {
        var result = new TaskCompletionSource<object?>();
        // Not inside the message handler of the WebView2: it would deliver
        // nothing more to the page as long as the window is open.
        BeginInvoke(() =>
        {
            try
            {
                using var form = new MessageForm(this, text, ok, cancel);
                result.TrySetResult(form.ShowDialog(this) == DialogResult.OK);
            }
            catch (Exception ex) { result.TrySetException(ex); }
        });
        return result.Task;
    }

    private sealed class MessageForm : Form
    {
        private readonly Button _first;

        public MessageForm(Form owner, string text, string ok, string? cancel)
        {
            var scale = owner.DeviceDpi / 96.0;
            int Px(double v) => (int)Math.Round(v * scale);

            AutoScaleMode = AutoScaleMode.None;
            Text = "Prompter4";
            Icon = owner.Icon;
            Font = new Font("Segoe UI", 11f);
            BackColor = FloatBack;
            ForeColor = Color.White;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MinimizeBox = MaximizeBox = ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;

            var label = new Label { Text = text, AutoSize = true, UseMnemonic = false, MaximumSize = new Size(Px(460), 0), Location = new Point(Px(20), Px(20)) };
            Controls.Add(label);

            Button Make(string caption, DialogResult r)
            {
                var b = new Button
                {
                    Text = caption, DialogResult = r, FlatStyle = FlatStyle.Flat, UseMnemonic = false,
                    BackColor = Color.FromArgb(0x15, 0x2c, 0x50), Size = new Size(Px(130), Px(38)),
                };
                b.FlatAppearance.BorderColor = Color.FromArgb(0x7f, 0xb0, 0xec);
                b.FlatAppearance.MouseOverBackColor = Color.FromArgb(0x31, 0x57, 0x8f);
                // The one Enter presses: light with dark letters.
                b.Enter += (_, _) => { b.BackColor = Color.FromArgb(0xe9, 0xf1, 0xff); b.ForeColor = Color.FromArgb(0x10, 0x23, 0x3f); b.FlatAppearance.MouseOverBackColor = Color.White; };
                b.Leave += (_, _) => { b.BackColor = Color.FromArgb(0x15, 0x2c, 0x50); b.ForeColor = Color.White; b.FlatAppearance.MouseOverBackColor = Color.FromArgb(0x31, 0x57, 0x8f); };
                Controls.Add(b);
                return b;
            }

            var okButton = Make(ok, DialogResult.OK);
            var cancelButton = cancel == null ? null : Make(cancel, DialogResult.Cancel);
            _first = cancelButton ?? okButton; // a stray Enter deletes nothing
            CancelButton = _first;

            var buttons = cancelButton == null ? okButton.Width : okButton.Width + Px(10) + cancelButton.Width;
            var width = Math.Max(Px(340), Math.Max(label.PreferredWidth, buttons) + Px(40));
            var top = label.Top + label.GetPreferredSize(new Size(Px(460), 0)).Height + Px(22);
            var right = width - Px(20);
            if (cancelButton != null) { cancelButton.Location = new Point(right - cancelButton.Width, top); right = cancelButton.Left - Px(10); }
            okButton.Location = new Point(right - okButton.Width, top);
            ClientSize = new Size(width, top + okButton.Height + Px(18));

            var at = new Point(owner.Left + (owner.Width - Width) / 2, owner.Top + (owner.Height - Height) / 2);
            if (!TestMode)
            {
                var work = Screen.FromControl(owner).WorkingArea;
                at = new Point(Math.Max(work.Left, Math.Min(at.X, work.Right - Width)), Math.Max(work.Top, Math.Min(at.Y, work.Bottom - Height)));
            }
            Location = at;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            _first.Select();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            FloatingForm.ColourFrame(Handle);
        }
    }

    private sealed class MenuColors : ProfessionalColorTable
    {
        private static readonly Color Hover = Color.FromArgb(0x3f, 0x6a, 0xad);
        private static readonly Color Line = Color.FromArgb(0x7f, 0xb0, 0xec);
        public override Color ToolStripDropDownBackground => FloatBack;
        public override Color MenuBorder => Line;
        public override Color MenuItemBorder => Line;
        public override Color MenuItemSelected => Hover;
        public override Color MenuItemSelectedGradientBegin => Hover;
        public override Color MenuItemSelectedGradientEnd => Hover;
        public override Color SeparatorDark => Line;
        public override Color SeparatorLight => FloatBack;
    }

    /// <summary>Frame around one panel of the control page.</summary>
    private sealed class FloatingForm : Form
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        public WebView2 View { get; } = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = FloatBack };
        public bool Placed;

        /// <summary>The operator closed the window (it is only hidden).</summary>
        public event Action? Hidden;

        public FloatingForm(string key)
        {
            Name = key;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            MinimizeBox = false;
            MaximizeBox = false;
            BackColor = FloatBack;
            MinimumSize = new Size(320, 200);
            Controls.Add(View);
        }

        protected override bool ShowWithoutActivation => TestMode;

        public void HideWindow()
        {
            Hide();
            Hidden?.Invoke();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ColourFrame(Handle);
        }

        /// <summary>Lighter blue title bar and light frame, so the window stands
        /// out from the dark page (COLORREF 0x00BBGGRR; Windows 11, ignored before).</summary>
        public static void ColourFrame(IntPtr handle)
        {
            void Set(int attribute, int value) => DwmSetWindowAttribute(handle, attribute, ref value, sizeof(int));
            Set(20, 1);        // dark mode: light ✕
            Set(34, 0xecb07f); // border
            Set(35, 0x90562f); // caption
            Set(36, 0xffffff); // caption text
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                HideWindow();
            }
            base.OnFormClosing(e);
        }
    }
}
