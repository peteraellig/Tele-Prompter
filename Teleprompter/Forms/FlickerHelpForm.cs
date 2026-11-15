using Teleprompter.Services;

namespace Teleprompter.Forms;

/// <summary>
/// Popup for the "Flickering?" button — the second-monitor scroll-stutter
/// workaround text (title/intro come from the controller page's own
/// translations), plus two dropdowns (resolution, then refresh rate at
/// that resolution) built from the monitor's actual supported modes with
/// full fractional precision (see DisplayModeInfo). Clicking "Testen"
/// applies the selected combination immediately and starts a countdown to
/// auto-revert — the same safety net Windows' own display settings dialog
/// uses, since a bad mode can leave the second monitor showing nothing at
/// all and there'd be no way to click a button on a screen you can't see.
/// This popup itself lives on/near the controller window (the primary
/// monitor), so it — and its revert controls — stay visible and usable no
/// matter what the second monitor does with a given mode.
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
public class FlickerHelpForm : Form
{
    private const int PopupWidth = 460;
    private const int ContentPadding = 16;
    private const int ButtonHeight = 40;
    private const int RevertSeconds = 15;

    private readonly string? _deviceName;
    private readonly List<DisplayModeInfo.PreciseMode> _modes;
    private readonly bool _isEnglish;
    private DisplayModeInfo.PreciseMode? _originalMode;
    private DisplayModeInfo.PreciseMode? _pendingMode;
    private System.Windows.Forms.Timer? _revertTimer;
    private int _secondsLeft;

    private readonly ComboBox _resolutionCombo;
    private readonly ComboBox _refreshCombo;
    private readonly Panel _revertBanner;
    private readonly Label _revertLabel;

    private record ResolutionOption(int Width, int Height)
    {
        public override string ToString() => $"{Width}×{Height}";
    }

    private record RefreshOption(ulong Millihertz)
    {
        public override string ToString() => $"{Millihertz / 1000.0:0.##} Hz";
    }

    public FlickerHelpForm(string title, string introText, string modesHeader, string? deviceName, List<DisplayModeInfo.PreciseMode> modes, string lang)
    {
        _deviceName = deviceName;
        _modes = modes;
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
        var boldFont = new Font("Segoe UI", 9f, FontStyle.Bold);

        var closeBtn = new Button { Text = T("Schliessen", "Close"), Dock = DockStyle.Bottom, Height = ButtonHeight, DialogResult = DialogResult.OK };
        closeBtn.Click += (_, _) => Close();

        // AutoSize + Padding on every button in this popup instead of a
        // fixed pixel Width — a hardcoded width sized for the German text
        // at 96 DPI clipped/hid itself entirely once actual font metrics
        // or a different DPI scale were involved. Buttons growing to fit
        // their own text sidesteps that whole class of bug.
        Button MakeButton(string text) => new()
        {
            Text = text,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(10, 4, 10, 4),
            Margin = new Padding(0, 0, 8, 0),
        };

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

        var content = new TableLayoutPanel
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
            Text = introText,
            Font = font,
            AutoSize = true,
            MaximumSize = new Size(contentWidth, 0),
            Margin = new Padding(0, 0, 0, 14),
        };
        content.Controls.Add(introLabel);

        _resolutionCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = contentWidth };
        _refreshCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = contentWidth - 100 };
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
            content.Controls.Add(_resolutionCombo);

            var rateLabel = new Label { Text = T("Bildwiederholrate", "Refresh rate"), Font = font, AutoSize = true, Margin = new Padding(0, 12, 0, 2) };
            content.Controls.Add(rateLabel);

            var rateRow = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            rateRow.Controls.Add(_refreshCombo);
            rateRow.Controls.Add(tryBtn);
            content.Controls.Add(rateRow);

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

            _resolutionCombo.SelectedIndexChanged += (_, _) => PopulateRefreshOptions(current);
            PopulateRefreshOptions(current);
        }

        Controls.Add(content);
        Controls.Add(_revertBanner);
        Controls.Add(closeBtn);
        AcceptButton = closeBtn;
        CancelButton = closeBtn;

        // Size the window to fit everything laid out above rather than
        // guessing a fixed height — German vs English intro text and
        // whether the modes section exists at all both change how tall
        // this needs to be. No cap: unlike the very first prototype (one
        // row per mode, potentially 30+), there are only ever two
        // dropdowns here now, so content height is small and predictable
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
    }

    private DisplayModeInfo.PreciseMode? GetCurrentMode() =>
        _deviceName != null ? DisplayModeInfo.GetCurrentMode(_deviceName) : null;

    private void PopulateRefreshOptions(DisplayModeInfo.PreciseMode? current)
    {
        if (_resolutionCombo.SelectedItem is not ResolutionOption selected) return;

        _refreshCombo.Items.Clear();
        var rates = _modes
            .Where(m => m.Width == selected.Width && m.Height == selected.Height)
            .Select(m => new RefreshOption(m.Millihertz))
            .Distinct()
            .OrderBy(r => r.Millihertz)
            .ToList();
        foreach (var r in rates) _refreshCombo.Items.Add(r);

        var currentIndex = current != null && current.Width == selected.Width && current.Height == selected.Height
            ? rates.FindIndex(r => r.Millihertz == current.Millihertz)
            : -1;
        _refreshCombo.SelectedIndex = currentIndex >= 0 ? currentIndex : 0;
    }

    private void TryCurrentSelection()
    {
        if (_deviceName == null) return;
        if (_resolutionCombo.SelectedItem is not ResolutionOption res) return;
        if (_refreshCombo.SelectedItem is not RefreshOption rate) return;

        var mode = new DisplayModeInfo.PreciseMode(res.Width, res.Height, rate.Millihertz);

        // Only captured on the very first test in this popup session, so a
        // second/third "Testen" click still reverts all the way back to
        // what the operator actually started with, not to a previous test.
        _originalMode ??= DisplayModeInfo.GetCurrentMode(_deviceName);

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
