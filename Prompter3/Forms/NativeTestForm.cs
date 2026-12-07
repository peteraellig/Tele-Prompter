using Teleprompter.Native;

namespace Teleprompter.Forms;

/// <summary>
/// Milestone-1 test bench (start with --nativetest): the native output on
/// the prompter monitor with sample text, and this small control window on
/// the main screen to start/stop, change speed and switch between whole-
/// pixel and subpixel movement and the two clock modes, with the live
/// measurement next to it. No controller, no devices, no HTTP API.
///
/// Keys (this window): Space start/stop, ←/→ speed ±10, S subpixel,
/// H measurements on the prompter, Home back to start, Esc quit.
/// Optional: --seconds N quits after N s, --autoplay starts right away.
/// </summary>
public sealed class NativeTestForm : Form
{
    private readonly NativeOutputForm _outputForm;
    private readonly Label _stats = new();
    private readonly Button _play = new();
    private readonly TrackBar _speed = new();
    private readonly Label _speedLabel = new();
    private readonly CheckBox _subpixel = new();
    private readonly CheckBox _hud = new();
    private readonly CheckBox _mirror = new();
    private readonly ComboBox _rotate = new();
    private readonly ComboBox _clock = new();
    private readonly NumericUpDown _fontSize = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 250 };
    private SceneSettings _scene;

    private NativeOutput Output => _outputForm.Output!;

    public NativeTestForm(string[] args)
    {
        NativeOutputForm.ForcePrimary = HasArg(args, "--screen", "primary");
        _outputForm = new NativeOutputForm();
        Text = "Prompter3 – Test native Ausgabe";
        StartPosition = FormStartPosition.Manual;
        var primary = Screen.PrimaryScreen!.WorkingArea;
        Bounds = new Rectangle(primary.X + 40, primary.Y + 40, 760, 420);
        Font = new Font("Segoe UI", 10f);
        KeyPreview = true;

        _scene = new SceneSettings { Text = SampleText(), FontSize = 80, StartMode = "ready" };

        var y = 12;
        _play.SetBounds(12, y, 150, 36);
        _play.Click += (_, _) => TogglePlay();
        var reset = new Button { Text = "Von vorne (Pos1)" };
        reset.SetBounds(172, y, 150, 36);
        reset.Click += (_, _) => { Output.Playing = false; Output.Reset(); };
        Controls.AddRange([_play, reset]);

        y += 48;
        _speedLabel.SetBounds(12, y + 4, 140, 24);
        _speed.SetBounds(152, y, 400, 40);
        _speed.Minimum = 10; _speed.Maximum = 500; _speed.TickFrequency = 50; _speed.Value = 150;
        _speed.ValueChanged += (_, _) => ApplySpeed();
        Controls.AddRange([_speedLabel, _speed]);

        y += 44;
        _subpixel.Text = "Subpixel (S)";
        _subpixel.SetBounds(12, y, 150, 26);
        _subpixel.CheckedChanged += (_, _) => Output.Subpixel = _subpixel.Checked;
        _hud.Text = "Messwerte auf Prompter (H)";
        _hud.SetBounds(172, y, 230, 26);
        _hud.Checked = true;
        _hud.CheckedChanged += (_, _) => Output.ShowHud = _hud.Checked;
        _mirror.Text = "Spiegeln";
        _mirror.SetBounds(412, y, 100, 26);
        _mirror.CheckedChanged += (_, _) => PushScene(_scene with { Mirror = _mirror.Checked });
        Controls.AddRange([_subpixel, _hud, _mirror]);

        y += 34;
        Controls.Add(new Label { Text = "Takt:", Bounds = new Rectangle(12, y + 3, 50, 24) });
        _clock.DropDownStyle = ComboBoxStyle.DropDownList;
        _clock.Items.AddRange(["Swapchain (Present 1)", "WaitForVBlank Prompter"]);
        _clock.SelectedIndex = 0;
        _clock.SetBounds(62, y, 220, 28);
        _clock.SelectedIndexChanged += (_, _) => Output.Clock = _clock.SelectedIndex == 1 ? ClockMode.OutputVBlank : ClockMode.Swapchain;
        Controls.Add(new Label { Text = "Drehen:", Bounds = new Rectangle(292, y + 3, 60, 24) });
        _rotate.DropDownStyle = ComboBoxStyle.DropDownList;
        _rotate.Items.AddRange(["0", "90", "180", "270"]);
        _rotate.SelectedIndex = 0;
        _rotate.SetBounds(352, y, 70, 28);
        _rotate.SelectedIndexChanged += (_, _) => PushScene(_scene with { Rotate = int.Parse((string)_rotate.SelectedItem!) });
        Controls.Add(new Label { Text = "Schrift:", Bounds = new Rectangle(432, y + 3, 60, 24) });
        _fontSize.SetBounds(492, y, 70, 28);
        _fontSize.Minimum = 20; _fontSize.Maximum = 240; _fontSize.Value = 80;
        _fontSize.ValueChanged += (_, _) => PushScene(_scene with { FontSize = (float)_fontSize.Value });
        Controls.AddRange([_clock, _rotate, _fontSize]);

        y += 40;
        _stats.SetBounds(12, y, 730, 180);
        _stats.Font = new Font("Consolas", 10f);
        Controls.Add(_stats);

        _outputForm.Show();
        Output.ShowHud = true;
        _subpixel.Checked = Output.Subpixel;
        PushScene(_scene);
        ApplySpeed();
        UpdatePlayButton();

        _timer.Tick += (_, _) => RefreshStats();
        _timer.Start();

        if (HasArg(args, "--clock", "vblank")) _clock.SelectedIndex = 1;
        if (args.Contains("--autoplay")) TogglePlay();
        var secIdx = Array.IndexOf(args, "--seconds");
        if (secIdx >= 0 && secIdx + 1 < args.Length && int.TryParse(args[secIdx + 1], out var secs))
        {
            var quit = new System.Windows.Forms.Timer { Interval = secs * 1000 };
            quit.Tick += (_, _) => { quit.Stop(); Close(); };
            quit.Start();
        }
    }

    private static bool HasArg(string[] args, string name, string value)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length && string.Equals(args[i + 1], value, StringComparison.OrdinalIgnoreCase);
    }

    private void PushScene(SceneSettings s)
    {
        _scene = s;
        Output.SetScene(s);
    }

    private void ApplySpeed()
    {
        Output.Speed = _speed.Value;
        _speedLabel.Text = $"Tempo {_speed.Value} px/s";
    }

    private void TogglePlay()
    {
        Output.Playing = !Output.Playing;
        UpdatePlayButton();
    }

    private void UpdatePlayButton() =>
        _play.Text = Output.Playing ? "■ Stopp (Leertaste)" : "▶ Start (Leertaste)";

    private void RefreshStats()
    {
        var s = Output.Stats;
        UpdatePlayButton();
        _stats.Text =
            $"Grafikkarte : {s.Adapter}\n" +
            $"Ausgang     : {s.Output}  {s.Width}x{s.Height}\n" +
            $"Monitor     : {s.MonitorHz:0.000} Hz (Windows)\n" +
            $"Render-Takt : {s.LoopHz:0.00} Hz   Jitter {s.JitterMs:0.00} ms   DXGI-Takt {(double.IsNaN(s.SyncHz) ? "–" : s.SyncHz.ToString("0.00") + " Hz")}\n" +
            $"Pro 0,5 s   : verloren {s.LostFrames}   wiederholt {(s.RepeatedFrames < 0 ? "–" : s.RepeatedFrames.ToString())}   Zeichnen max {s.DrawMs:0.00} ms\n" +
            $"Warten max  : {s.WaitMs:0.0} ms (Timeouts {s.WaitTimeouts})   Present max {s.PresentMs:0.0} ms\n" +
            $"Schritt     : {s.StepPx:0.000} px/Bild   {(s.Subpixel ? "Subpixel" : "ganze Pixel")}   Position {s.ScrollPx:0} px\n" +
            (s.Error != null ? $"Fehler      : {s.Error}\n" : "") +
            "\nLeertaste Start/Stopp · ←/→ Tempo · S Subpixel · H Messwerte · Pos1 von vorne · Esc Ende";
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        switch (e.KeyCode)
        {
            case Keys.Space: TogglePlay(); break;
            case Keys.Right: _speed.Value = Math.Min(_speed.Maximum, _speed.Value + 10); break;
            case Keys.Left: _speed.Value = Math.Max(_speed.Minimum, _speed.Value - 10); break;
            case Keys.S: _subpixel.Checked = !_subpixel.Checked; break;
            case Keys.H: _hud.Checked = !_hud.Checked; break;
            case Keys.Home: Output.Playing = false; Output.Reset(); break;
            case Keys.Escape: Close(); break;
            default: base.OnKeyDown(e); return;
        }
        e.Handled = true;
        e.SuppressKeyPress = true;
    }

    // Arrow keys and Space would otherwise move focus / click the focused button.
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData is Keys.Left or Keys.Right or Keys.Space)
        {
            OnKeyDown(new KeyEventArgs(keyData));
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _timer.Stop();
        _outputForm.Close();
        _outputForm.Dispose();
        base.OnFormClosed(e);
    }

    private static string SampleText()
    {
        const string para =
            "Guten Abend und herzlich willkommen. Dieser Text dient nur dazu, die native Ausgabe " +
            "auf dem Prompter-Bildschirm zu prüfen: Er soll gleichmässig und ohne Ruckeln nach oben " +
            "laufen, unabhängig davon, mit welcher Bildrate der Hauptbildschirm läuft.";
        var sb = new System.Text.StringBuilder();
        for (var i = 1; i <= 12; i++)
        {
            sb.Append("***").Append(i).Append('|').Append("Abschnitt ").Append(i).Append("***\n");
            sb.Append(para).Append("\n\n");
            sb.Append("Zahlen zum Mitlesen: ").Append(i).Append(" – eins, zwei, drei, vier, fünf.\n\n");
        }
        sb.Append("Ende des Testtexts.");
        return sb.ToString();
    }
}
