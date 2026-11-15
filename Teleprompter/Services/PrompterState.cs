using System.Text.Json;

namespace Teleprompter.Services;

/// <summary>
/// Mirrors the shared "state" dict the Flask backend used to hold — the
/// same handful of fields (text, playing, speed, ...), updated by partial
/// "control" messages from either window and broadcast back out. In-process
/// now, so this is just a locked dictionary instead of anything fancier.
/// </summary>
public class PrompterState
{
    private static readonly string[] ControlKeys =
    [
        "text", "playing", "speed", "fontSize", "mirror", "rotate",
        "startMode", "activeDocId", "showCuePill", "textColor", "textWidthPct",
        "textAlign", "scrollEnded", "blanked", "blankAutoOff",
    ];

    private readonly object _lock = new();
    private readonly Dictionary<string, JsonElement> _state = new();

    public PrompterState()
    {
        // Bilingual on purpose: at first start there's no way to know yet
        // which UI language the operator will pick.
        Seed("text",
            "Willkommen beim Teleprompter.\n\n" +
            "Wähle links aus der Liste ein bereits geladenes Dokument aus, tippe direkt " +
            "hier deinen Text und klicke auf \"Text übernehmen / speichern & an Anzeige senden\", " +
            "oder lade über \"Datei laden\" oben ein externes Word- oder Textdokument in die Liste links.\n\n" +
            "Auflösung: Stelle die Auflösung des 2. Bildschirms möglichst tief ein — idealerweise " +
            "unter 1280×720 (bei 16:10 1280×800), nicht höher. Der Prompter-Text braucht keine hohe " +
            "Auflösung, und der Rechner dankt es mit einem ruckelfreien Bild.\n\n" +
            "---\n\n" +
            "Welcome to the teleprompter.\n\n" +
            "Pick an already loaded document from the list on the left, type your text " +
            "directly here and click \"Apply / save text & send to display\", or use \"Load file\" " +
            "above to add an external Word or text document to the list on the left.\n\n" +
            "Resolution: Set the second screen's resolution as low as possible — ideally " +
            "under 1280×720 (1280×800 16:10), not higher. The prompter text doesn't need a high " +
            "resolution, and your computer will thank you with a smooth, stutter-free picture.");
        Seed("playing", false);
        Seed("speed", 150);
        Seed("fontSize", 80);
        Seed("mirror", false);
        Seed("rotate", 0);
        Seed("startMode", "black");
        Seed("activeDocId", (string?)null);
        Seed("showCuePill", true);
        Seed("textColor", "#ffffff");
        Seed("textWidthPct", 80);
        Seed("textAlign", "center");
        // Set by the display window itself when the scroll naturally
        // reaches the end of the text (see display.js) — lets the
        // controller's Start/Stop button say so instead of just quietly
        // reverting to "Start". Cleared again by AppHub whenever playback
        // (re)starts or the presenter jumps back to the beginning.
        Seed("scrollEnded", false);
        // "blanked" hides the presenter's text behind full black on the
        // real display (and the preview) without stopping playback —
        // never restored from localStorage, always starts false, since
        // starting an install/relaunch with the presentation screen
        // already blanked would be a confusing surprise.
        Seed("blanked", false);
        // Operator preference (persisted client-side like showCuePill):
        // when true, starting playback also clears "blanked" automatically
        // — see AppHub.SetPlaying.
        Seed("blankAutoOff", false);
    }

    private void Seed<T>(string key, T value) =>
        _state[key] = JsonSerializer.SerializeToElement(value, JsonOpts.Default);

    /// <summary>Full current state, for a window that just came online.</summary>
    public Dictionary<string, JsonElement> Snapshot()
    {
        lock (_lock) return new Dictionary<string, JsonElement>(_state);
    }

    /// <summary>
    /// Merges only the recognized keys present in <paramref name="incoming"/>
    /// into the shared state and returns just the subset that changed, so
    /// callers can broadcast a small delta instead of the whole state.
    /// </summary>
    public Dictionary<string, JsonElement> ApplyControl(Dictionary<string, JsonElement> incoming)
    {
        var changed = new Dictionary<string, JsonElement>();
        lock (_lock)
        {
            foreach (var key in ControlKeys)
            {
                if (incoming.TryGetValue(key, out var value))
                {
                    _state[key] = value;
                    changed[key] = value;
                }
            }
        }
        return changed;
    }
}
