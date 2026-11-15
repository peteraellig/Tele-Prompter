using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace Teleprompter.Services;

/// <summary>
/// Paragraph-by-paragraph .docx text extraction — the direct analog of the
/// python-docx usage in the Flask version's /upload route.
/// </summary>
public static class WordImporter
{
    public static string ExtractText(string path)
    {
        using var doc = WordprocessingDocument.Open(path, isEditable: false);
        var body = doc.MainDocumentPart?.Document?.Body;
        if (body == null) return "";
        var paragraphs = body.Elements<Paragraph>().Select(p => p.InnerText);
        return string.Join("\n", paragraphs);
    }
}
