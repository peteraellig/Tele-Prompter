using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace Teleprompter.Services;

/// <summary>
/// Plain paragraph-per-line .docx export — the write-side counterpart to
/// WordImporter (which already reads paragraphs the same way, one per
/// line). No formatting attempted: cue markers ("***label***") and
/// everything else round-trip as plain text, exactly as the operator sees
/// them in the textarea.
/// </summary>
public static class WordExporter
{
    public static void Save(string path, string text)
    {
        using var doc = WordprocessingDocument.Create(path, WordprocessingDocumentType.Document);
        var mainPart = doc.AddMainDocumentPart();
        mainPart.Document = new Document();
        var body = mainPart.Document.AppendChild(new Body());

        // A blank source line still needs its own (empty) paragraph, or
        // Word would silently collapse consecutive blank lines together —
        // Split with no options keeps empty entries.
        foreach (var line in text.Split('\n'))
        {
            var paragraph = new Paragraph();
            var run = new Run();
            // PreserveSpace keeps leading/trailing spaces and lets multiple
            // spaces survive the round trip instead of Word collapsing them.
            run.AppendChild(new Text(line.TrimEnd('\r')) { Space = SpaceProcessingModeValues.Preserve });
            paragraph.AppendChild(run);
            body.AppendChild(paragraph);
        }
    }
}
