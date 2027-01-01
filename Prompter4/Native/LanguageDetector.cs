using System.Text.RegularExpressions;

namespace Teleprompter.Native;

internal enum Lang { De, En, Fr, It, Es }

/// <summary>
/// Which language a piece of script is in - German, English, French,
/// Italian or Spanish - for the speech weights of the progress bar
/// (Peter 2026-12-07: check at load, by typical words; Spanish is common too).
///
/// Evidence, added up per language:
///   - frequent short words (articles, conjunctions, prepositions, auxiliary
///     verbs); a word shared by several languages ("la", "de", "en", "que")
///     counts 1/n for each of them,
///   - letters only one or two of them use (ä ö ü ß, ñ ¿ ¡, ç œ ê …),
///   - French elisions (l', d', qu', c'est),
///   - typical endings (-ung/-heit/-keit/-lich, -ing, -tion, -zione, -ción, -mente).
/// No decision (null) when there is too little evidence or two languages are
/// close; the caller then uses the language of the whole text.
/// </summary>
internal static class LanguageDetector
{
    private static readonly (Lang Lang, string Words)[] StopWords =
    {
        (Lang.De, "der die das den dem des ein eine einen einem einer und oder aber dass nicht ist sind war waren " +
                  "hat haben wird werden wurde zu mit von für auf bei nach aus wie auch noch nur sich wir ich er sie es " +
                  "im am vom zum zur über unter durch gegen ohne sehr schon wenn dann diese dieser dieses"),
        (Lang.En, "the a an and or but that this these those is are was were be been being have has had will would " +
                  "can could should of to in on at by for with from as it its we you they he she which who what not " +
                  "there their about into than then also just"),
        (Lang.Fr, "le la les un une des du de et ou mais que qui quoi est sont était être avoir a ont sera dans pour " +
                  "avec sur sous par pas ne plus ce cette ces il elle ils elles nous vous on au aux en y leur leurs " +
                  "très aussi comme où"),
        (Lang.It, "il lo la gli le i un uno una di da del della dello dei degli delle e ed o ma che chi non è sono " +
                  "era essere ha hanno avere per con su nel nella nei al alla ai come anche più molto questo questa " +
                  "quello quella si ci"),
        (Lang.Es, "el la los las un una unos unas de del al y o pero que quien no es son era ser estar está están " +
                  "ha han haber por para con en sin sobre se lo le les su sus como más muy también este esta estos " +
                  "pues cuando donde"),
    };

    private static readonly Dictionary<string, Lang[]> WordLangs = BuildWordLangs();

    private static Dictionary<string, Lang[]> BuildWordLangs()
    {
        var tmp = new Dictionary<string, HashSet<Lang>>(StringComparer.Ordinal);
        foreach (var (lang, words) in StopWords)
            foreach (var w in words.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (!tmp.TryGetValue(w, out var set)) tmp[w] = set = new HashSet<Lang>();
                set.Add(lang);
            }
        return tmp.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray(), StringComparer.Ordinal);
    }

    private static readonly Regex WordRx = new(@"\p{L}+", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex ElisionRx = new(@"\b(?:[ldcjnsm]|qu)['’]\p{L}", RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>Evidence per language (index = (int)Lang) and the number of words.</summary>
    public static (double[] Score, int Words) Score(string text)
    {
        var s = new double[5];
        var words = 0;
        foreach (Match m in WordRx.Matches(text))
        {
            words++;
            var w = m.Value.ToLowerInvariant();
            if (WordLangs.TryGetValue(w, out var langs))
                foreach (var l in langs) s[(int)l] += 1.0 / langs.Length;
            if (w.Length < 5) continue;
            if (w.EndsWith("ung") || w.EndsWith("heit") || w.EndsWith("keit") || w.EndsWith("lich") || w.Contains("sch")) s[(int)Lang.De] += 0.5;
            else if (w.EndsWith("ing") || w.EndsWith("ght") || w.StartsWith("th")) s[(int)Lang.En] += 0.5;
            else if (w.EndsWith("zione") || w.EndsWith("zioni") || w.EndsWith("ggi") || w.EndsWith("gli")) s[(int)Lang.It] += 0.5;
            else if (w.EndsWith("ción") || w.EndsWith("ciones") || w.EndsWith("dad")) s[(int)Lang.Es] += 0.5;
            else if (w.EndsWith("tion") || w.EndsWith("eux") || w.EndsWith("ment")) { s[(int)Lang.Fr] += 0.4; s[(int)Lang.En] += 0.1; }
            else if (w.EndsWith("mente")) { s[(int)Lang.It] += 0.25; s[(int)Lang.Es] += 0.25; }
        }
        foreach (var c in text)
        {
            switch (char.ToLowerInvariant(c))
            {
                case 'ä': case 'ö': case 'ü': case 'ß': s[(int)Lang.De] += 1; break;
                case 'ñ': case '¿': case '¡': s[(int)Lang.Es] += 2; break;
                case 'ç': case 'œ': case 'â': case 'ê': case 'î': case 'ô': case 'û': case 'ë': case 'ï': s[(int)Lang.Fr] += 1; break;
                case 'ì': case 'ò': case 'ù': s[(int)Lang.It] += 1; break;
                case 'è': case 'à': s[(int)Lang.Fr] += 0.5; s[(int)Lang.It] += 0.5; break;
                case 'á': case 'í': case 'ó': case 'ú': s[(int)Lang.Es] += 0.7; break;
            }
        }
        s[(int)Lang.Fr] += ElisionRx.Matches(text).Count;
        return (s, words);
    }

    /// <summary>The clear winner, or null (too short, too little evidence, or
    /// two languages close together).</summary>
    public static Lang? Detect(string text, int minWords = 4)
    {
        var (s, words) = Score(text);
        if (words < minWords) return null;
        int best = 0, second = -1;
        for (int i = 1; i < s.Length; i++)
        {
            if (s[i] > s[best]) { second = best; best = i; }
            else if (second < 0 || s[i] > s[second]) second = i;
        }
        var runnerUp = second >= 0 ? s[second] : 0;
        if (s[best] < 2 || s[best] < runnerUp * 1.5) return null;
        return (Lang)best;
    }

    /// <summary>Language of a whole script: the one with the most evidence,
    /// German if there is none at all.</summary>
    public static Lang Best(string text)
    {
        var (s, _) = Score(text);
        var best = 0;
        for (int i = 1; i < s.Length; i++) if (s[i] > s[best]) best = i;
        return s[best] > 0 ? (Lang)best : Lang.De;
    }

    public static string Code(Lang l) => l switch
    {
        Lang.En => "EN", Lang.Fr => "FR", Lang.It => "IT", Lang.Es => "ES", _ => "DE",
    };
}
