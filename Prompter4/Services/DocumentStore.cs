using System.Text.Json;

namespace Teleprompter.Services;

public record DocumentRecord(string Id, string Name, string Text, string ImportedAt, string UpdatedAt, bool Locked = false);

public record DocumentSummary(string Id, string Name, string ImportedAt, string UpdatedAt, bool Locked);

/// <summary>
/// JSON-file backed document store — direct port of the Python app's
/// documents/index.json logic. Every save is its own timestamped entry;
/// same filenames never overwrite each other, so "which version is
/// current" stays unambiguous (the caller marks one id as active).
/// </summary>
public class DocumentStore
{
    private readonly string _indexPath;
    private readonly object _lock = new();

    public DocumentStore(string dir)
    {
        Directory.CreateDirectory(dir);
        _indexPath = Path.Combine(dir, "index.json");
    }

    private List<DocumentRecord> Load()
    {
        if (!File.Exists(_indexPath)) return [];
        try
        {
            var json = File.ReadAllText(_indexPath);
            return JsonSerializer.Deserialize<List<DocumentRecord>>(json, JsonOpts.Default) ?? [];
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            // A corrupt index.json would otherwise fail every single
            // document operation with no way to recover short of manually
            // deleting the file. Move the bad file aside for possible
            // manual recovery and start fresh instead.
            try
            {
                var backupPath = _indexPath + $".corrupt-{DateTime.Now:yyyyMMdd-HHmmss}";
                File.Move(_indexPath, backupPath, overwrite: true);
            }
            catch
            {
                // Best effort — even if the backup fails, still recover with an empty list.
            }
            return [];
        }
    }

    private void Save(List<DocumentRecord> docs)
    {
        var tmp = _indexPath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(docs, JsonOpts.Indented));
        File.Copy(tmp, _indexPath, overwrite: true);
        File.Delete(tmp);
    }

    private static string Now() => DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss");

    public List<DocumentSummary> List()
    {
        lock (_lock)
        {
            return Load()
                .OrderByDescending(d => d.UpdatedAt, StringComparer.Ordinal)
                .Select(d => new DocumentSummary(d.Id, d.Name, d.ImportedAt, d.UpdatedAt, d.Locked))
                .ToList();
        }
    }

    public DocumentRecord? Get(string id)
    {
        lock (_lock) return Load().FirstOrDefault(d => d.Id == id);
    }

    public DocumentRecord Create(string name, string text)
    {
        lock (_lock)
        {
            var docs = Load();
            var now = Now();
            var doc = new DocumentRecord(Guid.NewGuid().ToString("N"), name, text, now, now);
            docs.Add(doc);
            Save(docs);
            return doc;
        }
    }

    public DocumentRecord? SaveText(string id, string text, string? name = null)
    {
        lock (_lock)
        {
            var docs = Load();
            var idx = docs.FindIndex(d => d.Id == id);
            if (idx < 0 || docs[idx].Locked) return null;
            var updated = docs[idx] with { Text = text, UpdatedAt = Now() };
            if (!string.IsNullOrWhiteSpace(name)) updated = updated with { Name = name };
            docs[idx] = updated;
            Save(docs);
            return updated;
        }
    }

    /// <summary>A locked document can be neither deleted nor overwritten.
    /// Its time stays as it is: the text hasn't changed.</summary>
    public bool SetLocked(string id, bool locked)
    {
        lock (_lock)
        {
            var docs = Load();
            var idx = docs.FindIndex(d => d.Id == id);
            if (idx < 0) return false;
            docs[idx] = docs[idx] with { Locked = locked };
            Save(docs);
            return true;
        }
    }

    public bool Delete(string id)
    {
        lock (_lock)
        {
            var docs = Load();
            var removed = docs.RemoveAll(d => d.Id == id && !d.Locked) > 0;
            if (removed) Save(docs);
            return removed;
        }
    }
}
