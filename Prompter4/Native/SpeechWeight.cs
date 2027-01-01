using System.Text.RegularExpressions;

namespace Teleprompter.Native;

/// <summary>
/// How long a piece of text takes to speak, in "speech units" ≈ syllables.
///
/// Not an absolute time: the progress bar measures the real speaker's rate in
/// units per second while the prompter runs, and divides the units still to
/// read by it. So the weights only need to be right relative to each other —
/// a number like "2026" is short on screen but long to say, a pause after a
/// sentence takes time although nothing is printed.
///
/// Rules (Weg 1, Peter 2026-12-07; no speech engine), per language
/// (German, English, French, Italian, Spanish - see <see cref="LanguageDetector"/>):
///   word         = vowel groups, with corrections:
///                  EN silent -e / -ed / -es, FR silent -e / -es,
///                  IT/ES two strong vowels (poeta, paese) or í/ú next to a vowel (día) = two syllables
///   SRF, USA     = all capitals, 2–5 letters → spelled, one unit per letter
///   numbers      = spoken in the paragraph's language (2026 → zweitausendsechsundzwanzig /
///                  two thousand twenty-six / deux mille vingt-six / duemilaventisei / dos mil veintiséis);
///                  decimal comma, in English decimal point; 1100–1999 as years in DE/EN
///   14:30, dates = hours/minutes, day/month/year
///   z. B., e.g., etc. … = the spoken form, % € $ & likewise
///   . ! ? : ;    = pause 1.5,   , – —  = pause 0.5
///   paragraph end 1.0, empty line 1.5 (added by the caller)
/// <see cref="TimeFactor"/> turns syllables of a language into "German/English
/// syllables", so one rate fits a script that switches language.
/// </summary>
internal static class SpeechWeight
{
    public const double SentencePause = 1.5;
    public const double CommaPause = 0.5;
    public const double ParagraphEnd = 1.0;
    public const double EmptyLine = 1.5;

    /// <summary>Rate assumed before the speaker has been measured (units/s,
    /// pauses included). From Peter's stopwatch reads of the sample texts
    /// (same ones the WPM defaults came from): German "Beispieltext" 905 units
    /// in 3:07 = 4.84/s, English "Sample text" 800 units in 2:56 = 4.55/s
    /// (with the English silent-e rules; 860 = 4.89/s before them). Mean.</summary>
    public const double NominalRate = 4.7;

    /// <summary>Syllables per second differ by language: Pellegrino, Coupé &amp;
    /// Marsico 2011 ("A cross-language perspective on speech information rate",
    /// Language 87/3) measured about DE 5.97, EN 6.19, FR 7.18, IT 6.99, ES 7.82.
    /// Relative to the DE/EN mean (6.08), on which <see cref="NominalRate"/> was
    /// calibrated. Not checked against Peter's own reads for FR/IT/ES yet.</summary>
    public static double TimeFactor(Lang l) => l switch
    {
        Lang.Fr => 6.08 / 7.18,
        Lang.It => 6.08 / 6.99,
        Lang.Es => 6.08 / 7.82,
        _ => 1.0,
    };

    private static readonly Dictionary<string, double> Abbreviations = new(StringComparer.OrdinalIgnoreCase)
    {
        // German
        ["z.b."] = 3, ["d.h."] = 2, ["u.a."] = 4, ["z.t."] = 2, ["usw."] = 4, ["bzw."] = 5, ["ca."] = 2,
        ["evtl."] = 4, ["inkl."] = 4, ["nr."] = 2, ["dr."] = 2, ["prof."] = 3, ["mio."] = 4, ["mrd."] = 4,
        ["fr."] = 2, ["st."] = 2, ["chf"] = 2, ["eur"] = 2,
        // English
        ["e.g."] = 4, ["i.e."] = 2, ["mr."] = 2, ["mrs."] = 2, ["ms."] = 1, ["no."] = 2, ["vs."] = 3,
        // French
        ["etc."] = 4, ["p.ex."] = 4, ["mme"] = 2, ["m."] = 2,
        // Italian
        ["ecc."] = 4, ["sig."] = 3, ["sig.ra"] = 4,
        // Spanish
        ["sr."] = 2, ["sra."] = 3, ["ud."] = 2, ["uds."] = 3,
    };

    private static readonly Regex Token = new(
        @"(?<abbr>\b(?:[zdu]\.\s?[bhatBHAT]\.|[ei]\.\s?[eg]\.|p\.\s?ex\.|usw\.|bzw\.|ca\.|evtl\.|inkl\.|Nr\.|Dr\.|Prof\.|Mio\.|Mrd\.|Fr\.|St\.|" +
        @"Mrs?\.|Ms\.|No\.|vs\.|etc\.|Mme\b|M\.(?=\s\p{Lu})|ecc\.|Sig\.(?:ra\b)?|Sra?\.|Uds?\.)|\b(?:CHF|EUR)\b)" +
        @"|(?<sym>[%€&$])" +
        @"|(?<date>\b\d{1,2}[./]\d{1,2}[./]\d{2,4}\b)" +
        @"|(?<time>\b\d{1,2}:\d{2}\b)" +
        @"|(?<num>\d+(?:['’.,]\d{3})*(?:[.,]\d+)?)" +
        @"|(?<word>\p{L}[\p{L}\p{M}'’\-]*)" +
        @"|(?<stop>[.!?…]+|[:;])" +
        @"|(?<comma>[,–—]|(?<=\s)-(?=\s))",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>Every spoken piece of <paramref name="text"/> with the index it
    /// starts at (to place it on its screen line) and its weight in syllables
    /// of <paramref name="lang"/> (not yet multiplied by <see cref="TimeFactor"/>).</summary>
    public static IEnumerable<(int Index, double Weight)> Tokens(string text, Lang lang)
    {
        foreach (Match m in Token.Matches(text))
        {
            double w;
            if (m.Groups["abbr"].Success)
                w = Abbreviations.TryGetValue(Regex.Replace(m.Value, @"\s", ""), out var spoken) ? spoken : Word(m.Value, lang);
            else if (m.Groups["sym"].Success) w = Symbol(m.Value[0], lang);
            else if (m.Groups["date"].Success)
            {
                var p = m.Value.Split('.', '/');
                // Day and month as ordinals/words (+1 each for the ending/name), year as a year.
                w = NumberSyllables(long.Parse(p[0]), lang) + 1 + NumberSyllables(long.Parse(p[1]), lang) + 1
                    + Number(p[2], lang);
            }
            else if (m.Groups["time"].Success)
            {
                var p = m.Value.Split(':');
                var min = int.Parse(p[1]);
                var glue = lang is Lang.De or Lang.Fr ? 1 : 0; // Uhr / heures
                w = NumberSyllables(int.Parse(p[0]), lang) + glue + (min == 0 ? 0 : NumberSyllables(min, lang));
            }
            else if (m.Groups["num"].Success) w = Number(m.Value, lang);
            else if (m.Groups["word"].Success) w = Word(m.Value, lang);
            else if (m.Groups["stop"].Success) w = SentencePause;
            else w = CommaPause;
            if (w > 0) yield return (m.Index, w);
        }
    }

    public static double Weigh(string text, Lang lang)
    {
        double sum = 0;
        foreach (var (_, w) in Tokens(text, lang)) sum += w;
        return sum;
    }

    private static readonly Regex CueRx = new(@"\*\*\*(.+?)\*\*\*", RegexOptions.Compiled);

    /// <summary>Speech units of a whole script per language, already times
    /// <see cref="TimeFactor"/> (so units / rate = seconds), for the reading
    /// time under the text box. Same rules as the progress bar (TextScene):
    /// cue markers left out, language per paragraph, else the script's.</summary>
    public static List<(Lang Lang, double Units)> EstimateScript(string text)
    {
        var plain = CueRx.Replace((text ?? "").Replace("\r\n", "\n").Replace('\r', '\n'), " ");
        var doc = LanguageDetector.Best(plain);
        var units = new Dictionary<Lang, double>();
        foreach (var para in plain.Split('\n'))
        {
            Lang lang;
            double raw;
            if (para.Trim().Length == 0) { lang = doc; raw = EmptyLine; }
            else { lang = LanguageDetector.Detect(para) ?? doc; raw = Weigh(para, lang) + ParagraphEnd; }
            units[lang] = units.GetValueOrDefault(lang) + raw * TimeFactor(lang);
        }
        if (plain.Trim().Length == 0) return new();
        return units.OrderByDescending(kv => kv.Value).Select(kv => (kv.Key, kv.Value)).ToList();
    }

    private static double Symbol(char c, Lang l) => c switch
    {
        '&' => 1,                                           // und / and / et / e / y
        '%' => l is Lang.It or Lang.Es ? 3 : 2,             // Prozent, percent, pour cent / per cento, por ciento
        '€' => l is Lang.It or Lang.Es ? 3 : 2,             // Euro / euro (e-u-ro), euros (e-u-ros)
        _ => l == Lang.Es ? 3 : 2,                          // Dollar / dólares
    };

    // ---- words ----

    private const string Vowels = "aeiouyäöüàâáéèêëíìîïóòôúùûœæ";
    private const string Strong = "aeoáéóàèò";
    private const string AccentedWeak = "íúìù";

    private static double Word(string w, Lang lang)
    {
        var letters = 0;
        var lower = false;
        foreach (var c in w)
        {
            if (!char.IsLetter(c)) continue;
            letters++;
            if (char.IsLower(c)) lower = true;
        }
        if (letters == 0) return 0;
        // SRF, USA, EU: spelled out, one unit per letter.
        if (!lower && letters is >= 2 and <= 5) return letters;
        return Syllables(w.ToLowerInvariant(), lang);
    }

    private static int Syllables(string w, Lang lang)
    {
        var hiatus = lang is Lang.It or Lang.Es;
        var n = 0;
        var prev = '\0';
        var inVowel = false;
        foreach (var ch in w)
        {
            var v = Vowels.IndexOf(ch) >= 0;
            if (v && !inVowel) n++;
            else if (v && hiatus && ((Strong.IndexOf(prev) >= 0 && Strong.IndexOf(ch) >= 0)
                                     || AccentedWeak.IndexOf(prev) >= 0 || AccentedWeak.IndexOf(ch) >= 0))
                n++; // po-e-ta, pa-e-se, dí-a
            inVowel = v;
            prev = ch;
        }
        if (n > 1)
        {
            var len = w.Length;
            if (lang == Lang.En)
            {
                // make, are (not: table, people, free)
                if (w.EndsWith('e') && !w.EndsWith("ee") && !(w.EndsWith("le") && len > 2 && Vowels.IndexOf(w[len - 3]) < 0)) n--;
                // walked (not: wanted), makes (not: boxes, changes)
                else if (w.EndsWith("ed") && len > 3 && "td".IndexOf(w[len - 3]) < 0) n--;
                else if (w.EndsWith("es") && len > 3 && "sxzcgh".IndexOf(w[len - 3]) < 0 && Vowels.IndexOf(w[len - 3]) < 0) n--;
            }
            else if (lang == Lang.Fr && (w.EndsWith('e') || w.EndsWith("es")))
                n--; // une, grande, elles (é is not e: été stays 2)
        }
        return Math.Max(1, n);
    }

    // ---- numbers ----

    private static double Number(string s, Lang lang)
    {
        // Decimal separator: point in English, comma elsewhere; a point or comma
        // followed by other than exactly 3 digits is a decimal one in any language.
        var dec = lang == Lang.En ? '.' : ',';
        var k = s.LastIndexOf(dec);
        if (k < 0)
        {
            var other = lang == Lang.En ? ',' : '.';
            var j = s.LastIndexOf(other);
            if (j >= 0 && s.Length - j - 1 != 3) k = j;
        }
        var intPart = k >= 0 ? s[..k] : s;
        var digits = new string(intPart.Where(char.IsAsciiDigit).ToArray());
        double w;
        if (digits.Length == 0) w = 0;
        else if (digits.Length > 12 || !long.TryParse(digits, out var n)) w = digits.Length * 1.5;
        // Plain four digits 1100–1999 are usually years: "neunzehnhundert…", "nineteen eighty-four".
        else if (digits.Length == 4 && intPart.Length == 4 && n is >= 1100 and <= 1999 && lang is Lang.De or Lang.En)
        {
            var hi = n / 100; var lo = n % 100;
            w = lang == Lang.De
                ? NumberSyllables(hi, lang) + 2 + (lo == 0 ? 0 : NumberSyllables(lo, lang))
                : NumberSyllables(hi, lang) + (lo == 0 ? 2 : lo < 10 ? 1 + NumberSyllables(lo, lang) : NumberSyllables(lo, lang));
        }
        else w = NumberSyllables(n, lang);
        if (k >= 0)
        {
            w += lang switch { Lang.En => 1, Lang.It => 3, _ => 2 }; // point / virgola / Komma, virgule, coma
            foreach (var c in s[(k + 1)..])
                if (char.IsAsciiDigit(c)) w += NumberSyllables(c - '0', lang);
        }
        return w;
    }

    // Syllables of the number words 0–19 and the tens 20–90, per language.
    private static readonly int[] DeOnes = { 1, 1, 1, 1, 1, 1, 1, 2, 1, 1, 1, 1, 1, 2, 2, 2, 2, 2, 2, 2 };
    private static readonly int[] DeTens = { 0, 0, 2, 2, 2, 2, 2, 2, 2, 2 };
    private static readonly int[] EnOnes = { 2, 1, 1, 1, 1, 1, 1, 2, 1, 1, 1, 3, 1, 2, 2, 2, 2, 3, 2, 2 };
    private static readonly int[] EnTens = { 0, 0, 2, 2, 2, 2, 2, 3, 2, 2 };
    private static readonly int[] FrOnes = { 2, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 2, 1, 1, 2, 2, 2 };
    private static readonly int[] FrTens = { 0, 0, 1, 1, 2, 2, 2 };              // vingt trente quarante cinquante soixante
    private static readonly int[] ItOnes = { 2, 2, 2, 1, 2, 2, 1, 2, 2, 2, 2, 3, 3, 3, 4, 3, 3, 4, 3, 4 };
    private static readonly int[] ItTens = { 0, 0, 2, 2, 3, 3, 3, 3, 3, 3 };
    private static readonly int[] EsOnes = { 2, 2, 1, 1, 2, 2, 1, 2, 2, 2, 1, 2, 2, 2, 3, 2, 3, 4, 4, 4 };
    private static readonly int[] EsTens = { 0, 0, 2, 2, 3, 3, 3, 3, 3, 3 };
    private static readonly int[] EsHundreds = { 0, 2, 3, 3, 4, 3, 3, 4, 4, 4 };  // cien(to), doscientos … novecientos

    /// <summary>Syllables of <paramref name="n"/> spoken in <paramref name="lang"/>.</summary>
    public static int NumberSyllables(long n, Lang lang)
    {
        if (n < 0) return 2 + NumberSyllables(-n, lang);
        if (n == 0) return lang switch { Lang.De => 1, _ => 2 };
        var total = 0;
        var billions = n / 1_000_000_000;
        var millions = n / 1_000_000 % 1000;
        var thousands = (int)(n / 1000 % 1000);
        var rest = (int)(n % 1000);

        if (billions > 0)
            total += (billions == 1 ? (lang == Lang.De ? 2 : 1) : NumberSyllables(billions, lang))
                     + lang switch { Lang.De => 4, Lang.It => 4, Lang.Es => 4, _ => 2 }; // Milliarde(n), miliardi, mil millones, billion, milliard
        if (millions > 0)
            total += (millions == 1 ? (lang == Lang.De ? 2 : 1) : Below1000((int)millions, lang))
                     + lang switch { Lang.De => 4, Lang.It => 3, Lang.Es => 3, _ => 2 }; // Millionen, milioni, millones, million
        if (thousands > 0)
            total += lang switch
            {
                Lang.De => (thousands == 1 ? 1 : Below1000(thousands, lang)) + 2,        // (ein)tausend
                Lang.En => Below1000(thousands, lang) + 2,                              // one thousand
                Lang.Fr => (thousands == 1 ? 0 : Below1000(thousands, lang)) + 1,        // mille
                Lang.It => thousands == 1 ? 2 : Below1000(thousands, lang) + 2,          // mille / -mila
                _ => (thousands == 1 ? 0 : Below1000(thousands, lang)) + 1,              // mil
            };
        if (rest > 0) total += Below1000(rest, lang);
        return total;
    }

    private static int Below1000(int n, Lang lang)
    {
        var h = n / 100;
        var r = n % 100;
        var s = 0;
        if (h > 0)
            s = lang switch
            {
                Lang.De => (h == 1 ? 1 : DeOnes[h]) + 2,      // (ein)hundert
                Lang.En => EnOnes[h] + 2,                    // one hundred
                Lang.Fr => (h == 1 ? 0 : FrOnes[h]) + 1,      // cent
                Lang.It => (h == 1 ? 0 : ItOnes[h]) + 2,      // cento
                _ => EsHundreds[h],
            };
        return r == 0 ? s : s + Below100(r, lang);
    }

    private static int Below100(int n, Lang lang)
    {
        var one = n % 10;
        var ten = n / 10;
        switch (lang)
        {
            case Lang.De:
                return n < 20 ? DeOnes[n] : DeTens[ten] + (one == 0 ? 0 : DeOnes[one] + 1);   // …und…
            case Lang.En:
                return n < 20 ? EnOnes[n] : EnTens[ten] + (one == 0 ? 0 : EnOnes[one]);
            case Lang.Fr:
                if (n < 20) return FrOnes[n];
                if (n < 70) return FrTens[ten] + (one == 0 ? 0 : one == 1 ? 2 : FrOnes[one]);  // vingt et un
                if (n < 80) return 2 + (n == 71 ? 1 : 0) + FrOnes[n - 60];                     // soixante-dix…
                return 2 + (n == 80 ? 0 : FrOnes[n - 80]);                                     // quatre-vingt(s)…
            case Lang.It:
                return n < 20 ? ItOnes[n] : ItTens[ten] + (one == 0 ? 0 : ItOnes[one]);
            default:
                if (n < 20) return EsOnes[n];
                if (n < 30) return n == 20 ? 2 : 2 + EsOnes[one];                              // veinte, veinti…
                return EsTens[ten] + (one == 0 ? 0 : 1 + EsOnes[one]);                         // treinta y…
        }
    }
}
