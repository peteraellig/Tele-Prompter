using System.Numerics;
using System.Text.RegularExpressions;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using FontStyle = Vortice.DirectWrite.FontStyle;

namespace Teleprompter.Native;

/// <summary>
/// The script, laid out once with DirectWrite and then only moved.
///
/// One text layout per paragraph (split at line breaks), plus one small
/// layout per visible cue pill. Splitting keeps every layout small and lets
/// <see cref="Draw"/> skip everything outside the screen, so the cost per
/// frame depends on what's visible, not on how long the script is.
///
/// Look follows the old display page: Arial bold (CSS weight 600 renders as
/// Arial Bold), line height 1.45 with the baseline placed like CSS does
/// (half the extra leading above), column width = pct × 90 % of the stage,
/// pills 0.4 em, upper case, "◆ name", yellow, centred.
/// </summary>
internal sealed class TextScene : IDisposable
{
    private static readonly Regex CueRegex = new(@"\*\*\*(.+?)\*\*\*", RegexOptions.Compiled);

    // Arial's own vertical metrics (em fractions) — what Chromium used for
    // CSS line boxes, so the baseline lands where it used to.
    private const float ArialAscent = 0.905f;
    private const float ArialDescent = 0.212f;
    private const float LineHeight = 1.45f;
    private const float MaxWidthFraction = 0.9f;

    private sealed class Block
    {
        public IDWriteTextLayout? Layout;
        public float X, Y, Width, Height;
        public bool IsPill;
        public float PillTextX, PillTextY;
    }

    private readonly IDWriteFactory _dw;
    private readonly List<Block> _blocks = new();
    private readonly Dictionary<string, float> _cueY = new();

    public float ContentHeight { get; private set; }
    public float LineStep { get; private set; }

    // Speech map for the progress bar: one entry per screen line, content y
    // range and its weight (SpeechWeight units), sorted by y. Pills and
    // hidden cue anchors weigh nothing - they're not read out.
    private readonly List<(float Y0, float Y1, double Cum0, double W)> _speech = new();

    /// <summary>All speech units of the script.</summary>
    public double TotalWeight { get; private set; }

    /// <summary>Detected languages with at least 10 % of the speech, most
    /// first: "DE", "DE+FR". Each paragraph is checked on its own; short or
    /// unclear ones take the language of the whole script.</summary>
    public string Languages { get; private set; } = "";
    private Lang _docLang = Lang.De;
    private readonly Dictionary<Lang, double> _langUnits = new();

    public TextScene(IDWriteFactory dw) => _dw = dw;

    /// <summary>Ascent/descent of the font's bold face as em fractions (for
    /// placing the baseline like CSS does). Arial's known values if the font
    /// can't be found.</summary>
    private (float Ascent, float Descent) VerticalMetrics(string family)
    {
        if (family == "Arial") return (ArialAscent, ArialDescent);
        try
        {
            using var collection = _dw.GetSystemFontCollection(false);
            if (!collection.FindFamilyName(family, out var index)) return (ArialAscent, ArialDescent);
            using var fam = collection.GetFontFamily(index);
            using var font = fam.GetFirstMatchingFont(FontWeight.Bold, FontStretch.Normal, FontStyle.Normal);
            var m = font.Metrics;
            if (m.DesignUnitsPerEm == 0) return (ArialAscent, ArialDescent);
            return (m.Ascent / (float)m.DesignUnitsPerEm, m.Descent / (float)m.DesignUnitsPerEm);
        }
        catch
        {
            return (ArialAscent, ArialDescent);
        }
    }

    public void Build(SceneSettings s, float stageW)
    {
        Clear();

        var fontSize = Math.Clamp(s.FontSize, 8f, 400f);
        var lineH = fontSize * LineHeight;
        var family = SceneSettings.NormalizeFontFamily(s.FontFamily);
        var (ascent, descent) = VerticalMetrics(family);
        var baseline = fontSize * ((LineHeight - ascent - descent) / 2f + ascent);
        LineStep = fontSize * 1.4f; // same "one line" nudge as display.js

        var widthFrac = Math.Clamp(s.TextWidthPct, 10, 100) / 100f * MaxWidthFraction;
        var colW = MathF.Floor(stageW * widthFrac);
        var colX = MathF.Floor((stageW - colW) / 2f);

        using var format = _dw.CreateTextFormat(family, null, FontWeight.Bold, FontStyle.Normal, FontStretch.Normal, fontSize, "de-ch");
        format.SetLineSpacing(LineSpacingMethod.Uniform, lineH, baseline);
        format.WordWrapping = WordWrapping.EmergencyBreak;
        format.TextAlignment = s.TextAlign switch
        {
            "left" => TextAlignment.Leading,
            "right" => TextAlignment.Trailing,
            "justify" => TextAlignment.Justified,
            _ => TextAlignment.Center,
        };

        var pillFont = fontSize * 0.4f;
        using var pillFormat = _dw.CreateTextFormat("Arial", null, FontWeight.Bold, FontStyle.Normal, FontStretch.Normal, pillFont, "de-ch");
        pillFormat.WordWrapping = WordWrapping.NoWrap;

        var text = (s.Text ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
        var y = 0f;
        _docLang = LanguageDetector.Best(CueRegex.Replace(text, " "));

        // Pending text of the current paragraph run, and invisible anchors
        // (cue label → char index) found in it when pills are switched off.
        var paragraph = new System.Text.StringBuilder();
        var anchors = new List<(string Label, int Index)>();

        void FlushParagraph()
        {
            var layout = _dw.CreateTextLayout(paragraph.Length == 0 ? " " : paragraph.ToString(), format, colW, 100000f);
            var h = layout.Metrics.Height;
            if (paragraph.Length == 0) h = lineH;
            foreach (var (label, index) in anchors)
            {
                layout.HitTestTextPosition((uint)Math.Min(index, Math.Max(0, paragraph.Length - 1)), false, out _, out var ay, out _);
                _cueY.TryAdd(label, y + ay);
            }
            _blocks.Add(new Block { Layout = layout, X = colX, Y = y, Width = colW, Height = h });
            AddSpeech(layout, paragraph.ToString(), y, h);
            y += h;
            paragraph.Clear();
            anchors.Clear();
        }

        foreach (var line in text.Split('\n'))
        {
            var last = 0;
            var hadPill = false;
            foreach (Match m in CueRegex.Matches(line))
            {
                var raw = m.Groups[1].Value;
                var pipe = raw.IndexOf('|');
                var name = pipe >= 0 ? raw[(pipe + 1)..] : raw;
                paragraph.Append(line, last, m.Index - last);
                last = m.Index + m.Length;

                if (!s.ShowCuePill)
                {
                    anchors.Add((raw, paragraph.Length));
                    continue;
                }

                // Pill = its own block between two pieces of text, like the
                // old CSS display:block pill. Text before it on the same
                // line ends there (only if there was any).
                if (paragraph.ToString().Trim().Length > 0) FlushParagraph();
                else paragraph.Clear();
                AddPill(raw, name, pillFormat, pillFont, stageW, ref y);
                hadPill = true;
            }
            paragraph.Append(line, last, line.Length - last);
            if (hadPill && paragraph.ToString().Trim().Length == 0) { paragraph.Clear(); anchors.Clear(); continue; }
            FlushParagraph();
        }

        ContentHeight = y;

        var all = _langUnits.Values.Sum();
        Languages = all <= 0 ? "" : string.Join("+", _langUnits
            .Where(kv => kv.Value >= all * 0.1)
            .OrderByDescending(kv => kv.Value)
            .Select(kv => LanguageDetector.Code(kv.Key)));
    }

    /// <summary>Weights of one paragraph, spread over its screen lines: syllables
    /// in the paragraph's own language (or the script's, if it is too short to
    /// tell), times that language's <see cref="SpeechWeight.TimeFactor"/>.</summary>
    private void AddSpeech(IDWriteTextLayout layout, string text, float top, float height)
    {
        if (text.Trim().Length == 0)
        {
            AddLine(top, top + height, SpeechWeight.EmptyLine * SpeechWeight.TimeFactor(_docLang));
            return;
        }
        var lang = LanguageDetector.Detect(text) ?? _docLang;
        var factor = SpeechWeight.TimeFactor(lang);

        var count = (int)layout.Metrics.LineCount;
        var lines = new LineMetrics[Math.Max(1, count)];
        layout.GetLineMetrics(lines, out var actual);
        count = Math.Max(1, (int)Math.Min(actual, (uint)lines.Length));

        var starts = new int[count];
        var weights = new double[count];
        for (int i = 1; i < count; i++) starts[i] = starts[i - 1] + (int)lines[i - 1].Length;
        foreach (var (index, w) in SpeechWeight.Tokens(text, lang))
        {
            var line = Array.BinarySearch(starts, index);
            if (line < 0) line = ~line - 1;
            weights[Math.Clamp(line, 0, count - 1)] += w;
        }
        weights[count - 1] += SpeechWeight.ParagraphEnd;
        _langUnits[lang] = _langUnits.GetValueOrDefault(lang) + weights.Sum();

        var y = top;
        for (int i = 0; i < count; i++)
        {
            var y1 = i == count - 1 || actual == 0 ? top + height : y + lines[i].Height;
            AddLine(y, y1, weights[i] * factor);
            y = y1;
        }
    }

    private void AddLine(float y0, float y1, double w)
    {
        if (w <= 0) return;
        _speech.Add((y0, Math.Max(y1, y0 + 1), TotalWeight, w));
        TotalWeight += w;
    }

    /// <summary>Speech units read once content line <paramref name="y"/> is on
    /// the reading line: lines above count fully, the line on it partly.</summary>
    public double WeightAbove(double y)
    {
        if (_speech.Count == 0) return 0;
        int lo = 0, hi = _speech.Count - 1, found = -1;
        while (lo <= hi)
        {
            var mid = (lo + hi) / 2;
            if (_speech[mid].Y0 <= y) { found = mid; lo = mid + 1; } else hi = mid - 1;
        }
        if (found < 0) return 0;
        var e = _speech[found];
        if (y >= e.Y1) return e.Cum0 + e.W;
        return e.Cum0 + e.W * (y - e.Y0) / (e.Y1 - e.Y0);
    }

    private void AddPill(string raw, string name, IDWriteTextFormat pillFormat, float pillFont, float stageW, ref float y)
    {
        var layout = _dw.CreateTextLayout("◆ " + name.ToUpperInvariant(), pillFormat, 100000f, 100000f);
        var m = layout.Metrics;
        var padX = pillFont * 0.6f;
        var padY = pillFont * 0.15f;
        var margin = pillFont * 0.5f;
        var w = MathF.Ceiling(m.WidthIncludingTrailingWhitespace + 2 * padX);
        var h = MathF.Ceiling(m.Height + 2 * padY);
        var x = MathF.Floor((stageW - w) / 2f);
        var top = y + margin;
        _cueY.TryAdd(raw, top);
        _blocks.Add(new Block
        {
            Layout = layout, IsPill = true, X = x, Y = top, Width = w, Height = h,
            PillTextX = padX, PillTextY = padY,
        });
        y = top + h + margin;
    }

    /// <summary>Y of a cue (pill top or anchor line) inside the content, or null.</summary>
    public float? CueY(string label) => _cueY.TryGetValue(label, out var v) ? v : null;

    /// <summary>Draws all blocks that intersect 0..stageH, with the content's
    /// top edge at <paramref name="top"/> (stage pixels, may be fractional).</summary>
    public void Draw(ID2D1DeviceContext dc, ID2D1Brush text, ID2D1Brush pillBg, ID2D1Brush pillText,
                     float top, float stageH, DrawTextOptions options)
    {
        foreach (var b in _blocks)
        {
            var by = top + b.Y;
            if (by + b.Height < 0 || by > stageH) continue;
            if (b.IsPill)
            {
                var r = new System.Drawing.RectangleF(b.X, by, b.Width, b.Height);
                dc.FillRoundedRectangle(new RoundedRectangle(r, b.Height / 2f, b.Height / 2f), pillBg);
                dc.DrawTextLayout(new Vector2(b.X + b.PillTextX, by + b.PillTextY), b.Layout!, pillText, options);
            }
            else
            {
                dc.DrawTextLayout(new Vector2(b.X, by), b.Layout!, text, options);
            }
        }
    }

    private void Clear()
    {
        foreach (var b in _blocks) b.Layout?.Dispose();
        _blocks.Clear();
        _cueY.Clear();
        _speech.Clear();
        TotalWeight = 0;
        _langUnits.Clear();
        Languages = "";
        ContentHeight = 0;
    }

    public void Dispose() => Clear();
}
