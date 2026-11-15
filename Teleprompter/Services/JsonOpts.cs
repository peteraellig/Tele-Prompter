using System.Text.Json;

namespace Teleprompter.Services;

/// <summary>
/// One shared JSON policy (camelCase) used everywhere — the wire format to
/// the WebView2 pages, and the documents/index.json file on disk — so
/// controller.js/display.js can keep using the same property names
/// (doc.id, doc.updatedAt, ...) they always have.
/// </summary>
public static class JsonOpts
{
    public static readonly JsonSerializerOptions Default = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public static readonly JsonSerializerOptions Indented = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };
}
