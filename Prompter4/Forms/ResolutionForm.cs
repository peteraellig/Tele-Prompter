using Teleprompter.Services;

namespace Teleprompter.Forms;

/// <summary>
/// Popup for the "2nd screen resolution" button (title/intro come from the
/// controller page's own translations): one dropdown with the resolutions
/// the prompter monitor supports (see DisplayModeInfo). Normally not
/// needed — Prompter4 is smooth at any resolution — but a lower resolution
/// can help a weak PC. The refresh rate is not offered (Peter, 2026-12-06):
/// the current rate is kept, or the nearest one the monitor offers at the
/// new resolution. Clicking "Testen" applies it immediately and starts a countdown to
/// auto-revert — the same safety net Windows' own display settings dialog
/// uses, since a bad mode can leave the second monitor showing nothing at
/// all and there'd be no way to click a button on a screen you can't see.
/// This popup itself lives on/near the controller window (the primary
/// monitor), so it — and its revert controls — stay visible and usable no
/// matter what the second monitor does with a given mode.
///
/// Without a second monitor there is nothing to pick: the window then only
/// says so (Peter 2026-12-31: a missing button looked like a fault), and
/// fills itself as soon as one is connected (see Recheck).
///
/// Non-modal (.Show(), not ShowDialog()) so the controller stays usable
/// while it's open; owned by ControllerForm so it stays on top of it and
/// closes automatically if the controller does. Unlike this app's other
/// native (non-web) dialogs (CrashHandler, the single-instance/WebView2-
/// missing MessageBoxes, which stay German-only), this one follows the
/// controller page's own DE/EN language toggle — it's opened directly from
/// that page and shows title/intro text already localized by the caller,
/// so leaving just the button chrome hardcoded German would have been an
/// inconsistent half-translation.
/// </summary>
public class ResolutionForm : Form
{
    private const int PopupWidth = 460;
    private const int ContentPadding = 16;
    private const int ButtonHeight = 40;
    private const int RevertSeconds = 15;

    /// <summary>The prompter monitor as it is right now; Device null = none.</summary>
    public sealed record Monitor(string? Device, string Header, List<DisplayModeInfo.PreciseMode> Modes);

    private readonly Func<Monitor> _find;
    private readonly string _introText;
    private Monitor _monitor;
    private string? _deviceName;
    private List<DisplayModeInfo.PreciseMode> _modes = [];
    private TableLayoutPanel? _content;
    private System.Windows.Forms.Timer? _recheckTimer;
    private readonly bool _isEnglish;
    private DisplayModeInfo.PreciseMode? _originalMode;
    private DisplayModeInfo.PreciseMode? _pendingMode;
    private System.Windows.Forms.Timer? _revertTimer;
    private int _secondsLeft;

    private ComboBox _resolutionCombo = new();
    private readonly Panel _revertBanner;
    private readonly Label _revertLabel;

    private record ResolutionOption(int Width, int Height)
    {
        public override string ToString() => $"{Width}×{Height}";
    }

    public ResolutionForm(string title, string introText, string lang, Func<Monitor> find)
    {
        _find = find;
        _introText = introText;
        _monitor = find();
        _isEnglish = lang == "en";

        Text = title;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;

        // A test left pending when the popup closes would leave the
        // monitor on a mode the operator never confirmed — revert first.
        FormClosing += (_, _) => RevertIfPending();

        var font = new Font("Segoe UI", 10f);

        var closeBtn = new Button { Text = T("Schliessen", "Close"), Dock = DockStyle.Bottom, Height = ButtonHeight, DialogResult = DialogResult.OK };
        closeBtn.Click += (_, _) => Close();

        var keepBtn = MakeButton(T("Übernehmen", "Apply"));
        var revertBtn = MakeButton(T("Zurücksetzen", "Reset"));
        revertBtn.Margin = new Padding(0);
        keepBtn.Click += (_, _) => KeepCurrentMode();
        revertBtn.Click += (_, _) => RevertIfPending();

        // Right-aligned button pair via Dock, not absolute coordinates —
        // same reasoning as above, and it also means the label to its left
        // can never visually run underneath/behind the buttons regardless
        // of how long the text gets.
        var revertButtons = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(0, 8, ContentPadding, 0),
        };
        revertButtons.Controls.Add(keepBtn);
        revertButtons.Controls.Add(revertBtn);

        _revertLabel = new Label
        {
            AutoSize = false,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Font = font,
            Padding = new Padding(ContentPadding, 0, 0, 0),
        };

        _revertBanner = new Panel
        {
            Dock = DockStyle.Top,
            Height = 46,
            BackColor = Color.FromArgb(255, 212, 0),
            Visible = false,
        };
        _revertBanner.Controls.Add(_revertLabel);
        _revertBanner.Controls.Add(revertButtons);

        Controls.Add(_revertBanner);
        Controls.Add(closeBtn);
        AcceptButton = closeBtn;
        CancelButton = closeBtn;
        BuildContent();

        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

    // AutoSize + Padding on every button in this popup instead of a
    // fixed pixel Width — a hardcoded width sized for the German text
    // at 96 DPI clipped/hid itself entirely once actual font metrics
    // or a different DPI scale were involved. Buttons growing to fit
    // their own text sidesteps that whole class of bug.
    private static Button MakeButton(string text) => new()
    {
        Text = text,
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        Padding = new Padding(10, 4, 10, 4),
        Margin = new Padding(0, 0, 8, 0),
    };

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        if (!IsHandleCreated || IsDisposed) return;
        BeginInvoke(() =>
        {
            // Windows reports a new monitor in several steps: look once it is quiet.
            _recheckTimer ??= NewRecheckTimer();
            _recheckTimer.Stop();
            _recheckTimer.Start();
        });
    }

    private System.Windows.Forms.Timer NewRecheckTimer()
    {
        var timer = new System.Windows.Forms.Timer { Interval = 700 };
        timer.Tick += (_, _) => { timer.Stop(); Recheck(); };
        return timer;
    }

    /// <summary>A monitor came, went or was swapped: fill the window anew.</summary>
    public void Recheck()
    {
        var now = _find();
        // The test itself changes the mode too; the countdown must go on.
        if (_pendingMode != null && now.Device != null) return;
        if (now.Device == _monitor.Device && now.Header == _monitor.Header && now.Modes.Count == _monitor.Modes.Count) return;
        if (_pendingMode != null) RevertIfPending();
        _monitor = now;
        BuildContent();
    }

    protected override void Dispose(bool disposing)
    {
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        if (disposing) _recheckTimer?.Dispose();
        base.Dispose(disposing);
    }

    private void BuildContent()
    {
        _deviceName = _monitor.Device;
        _modes = _monitor.Modes;
        var (deviceName, modes, modesHeader) = (_deviceName, _modes, _monitor.Header);
        var font = new Font("Segoe UI", 10f);
        var boldFont = new Font("Segoe UI", 9f, FontStyle.Bold);
        SuspendLayout();
        if (_content != null) { Controls.Remove(_content); _content.Dispose(); }

        var content = _content = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(ContentPadding),
            ColumnCount = 1,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
        };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var contentWidth = PopupWidth - ContentPadding * 2;

        var introLabel = new Label
        {
            Text = deviceName != null ? _introText : T(
                "Kein 2. Bildschirm erkannt oder angeschlossen.\n\n" +
                "Prompter-Bildschirm anschliessen und in Windows auf «Erweitern» stellen (Windows-Taste + P). Die Auswahl erscheint dann hier von selbst.",
                "No 2nd screen detected or connected.\n\n" +
                "Connect the prompter screen and set Windows to \"Extend\" (Windows key + P). The selection then appears here by itself."),
            Font = font,
            AutoSize = true,
            MaximumSize = new Size(contentWidth, 0),
            Margin = new Padding(0, 0, 0, 14),
        };
        content.Controls.Add(introLabel);

        _resolutionCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = contentWidth - 100 };
        var tryBtn = MakeButton(T("Testen", "Test"));
        tryBtn.Margin = new Padding(10, 0, 0, 0);
        tryBtn.Click += (_, _) => TryCurrentSelection();

        if (deviceName != null && modes.Count > 0)
        {
            var headerLabel = new Label
            {
                Text = modesHeader,
                Font = boldFont,
                AutoSize = true,
                MaximumSize = new Size(contentWidth, 0),
                Margin = new Padding(0, 0, 0, 8),
            };
            content.Controls.Add(headerLabel);

            var resLabel = new Label { Text = T("Auflösung", "Resolution"), Font = font, AutoSize = true, Margin = new Padding(0, 0, 0, 2) };
            content.Controls.Add(resLabel);

            var resRow = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            resRow.Controls.Add(_resolutionCombo);
            resRow.Controls.Add(tryBtn);
            content.Controls.Add(resRow);

            var current = GetCurrentMode();
            var resolutions = modes
                .Select(m => new ResolutionOption(m.Width, m.Height))
                .Distinct()
                .ToList();
            foreach (var r in resolutions) _resolutionCombo.Items.Add(r);

            var currentResIndex = current != null
                ? resolutions.FindIndex(r => r.Width == current.Width && r.Height == current.Height)
                : -1;
            _resolutionCombo.SelectedIndex = currentResIndex >= 0 ? currentResIndex : 0;
        }

        // In front = laid out last: fills what banner and button leave over.
        Controls.Add(content);
        content.BringToFront();

        // Size the window to fit everything laid out above rather than
        // guessing a fixed height — German vs English intro text and
        // whether the modes section exists at all both change how tall
        // this needs to be. No cap: unlike the very first prototype (one
        // row per mode, potentially 30+), there is only one
        // dropdown here now, so content height is small and predictable
        // — nothing to cut off or need a scrollbar for.
        //
        // The revert banner's height is reserved unconditionally, even
        // though it starts Visible = false — it's Dock = Top, so while
        // hidden it contributes 0 to the layout, and the window's overall
        // ClientSize is only ever computed once, right here. Without this,
        // making the banner visible later (StartRevertCountdown) would
        // squeeze the rest of the content into the same fixed window
        // height instead of the window growing to fit it.
        var neededHeight = content.PreferredSize.Height + _revertBanner.Height + ButtonHeight + 20;
        ClientSize = new Size(PopupWidth, neededHeight);
        ResumeLayout(true);
    }

    private DisplayModeInfo.PreciseMode? GetCurrentMode() =>
        _deviceName != null ? DisplayModeInfo.GetCurrentMode(_deviceName) : null;

    /// <summary>The rate for a resolution: the one the monitor runs at right
    /// now (exactly, e.g. 59.940 Hz), else the nearest one offered there.
    /// Only rates from the monitor's own mode list, so Windows accepts it.</summary>
    private ulong? PickRate(ResolutionOption res, ulong currentMillihertz)
    {
        var rates = _modes
            .Where(m => m.Width == res.Width && m.Height == res.Height)
            .Select(m => m.Millihertz)
            .Distinct()
            .ToList();
        if (rates.Count == 0) return null;
        return rates
            .OrderBy(r => r > currentMillihertz ? r - currentMillihertz : currentMillihertz - r)
            .ThenByDescending(r => r) // equally close: the higher one (smoother)
            .First();
    }

    private void TryCurrentSelection()
    {
        if (_deviceName == null) return;
        if (_resolutionCombo.SelectedItem is not ResolutionOption res) return;

        // Only captured on the very first test in this popup session, so a
        // second/third "Testen" click still reverts all the way back to
        // what the operator actually started with, not to a previous test.
        _originalMode ??= DisplayModeInfo.GetCurrentMode(_deviceName);

        // Keep the rate the operator started with (not that of a previous test).
        var baseRate = _originalMode?.Millihertz ?? 60_000;
        if (PickRate(res, baseRate) is not ulong rate) return;
        var mode = new DisplayModeInfo.PreciseMode(res.Width, res.Height, rate);

        if (!DisplayModeInfo.TryApplyMode(_deviceName, mode))
        {
            System.Windows.Forms.MessageBox.Show(this,
                T("Dieser Modus konnte nicht angewendet werden.", "This mode could not be applied."), "Teleprompter",
                System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Warning);
            return;
        }

        _pendingMode = mode;
        StartRevertCountdown(mode);
    }

    private void StartRevertCountdown(DisplayModeInfo.PreciseMode mode)
    {
        _secondsLeft = RevertSeconds;
        UpdateRevertLabel(mode);
        _revertBanner.Visible = true;

        _revertTimer?.Stop();
        _revertTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        _revertTimer.Tick += (_, _) =>
        {
            _secondsLeft--;
            if (_secondsLeft <= 0) { RevertIfPending(); return; }
            UpdateRevertLabel(mode);
        };
        _revertTimer.Start();
    }

    private void UpdateRevertLabel(DisplayModeInfo.PreciseMode mode) =>
        _revertLabel.Text = T(
            $"Test: {mode.Width}×{mode.Height} @ {mode.Hz:0.##} Hz — Zurücksetzen in {_secondsLeft}s",
            $"Test: {mode.Width}×{mode.Height} @ {mode.Hz:0.##} Hz — Reset in {_secondsLeft}s");

    private string T(string de, string en) => _isEnglish ? en : de;

    /// <summary>Stops the countdown and re-applies the just-tried mode
    /// with saveToDatabase: true — the operator has judged it good, so it
    /// should stick through a reboot, not just until this popup closes.</summary>
    private void KeepCurrentMode()
    {
        _revertTimer?.Stop();
        _revertTimer = null;
        _revertBanner.Visible = false;

        if (_deviceName != null && _pendingMode != null)
            DisplayModeInfo.TryApplyMode(_deviceName, _pendingMode, saveToDatabase: true);

        _originalMode = null; // nothing left to revert to; a later test starts a fresh baseline
        _pendingMode = null;
    }

    private void RevertIfPending()
    {
        _revertTimer?.Stop();
        _revertTimer = null;
        _revertBanner.Visible = false;

        if (_deviceName != null && _originalMode != null)
            DisplayModeInfo.TryApplyMode(_deviceName, _originalMode);
        _originalMode = null;
        _pendingMode = null;
    }
}
