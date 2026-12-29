using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace GECO.Omni.Memory.Documents.Parsers;

/// <summary>
/// Parses <c>application/vnd.openxmlformats-officedocument.wordprocessingml.document</c>
/// (.docx) streams using DocumentFormat.OpenXml.
/// Each heading in the document starts a new <see cref="DocumentSection"/>.
/// </summary>
public sealed class WordDocumentParser : IDocumentParser
{
    private const string DocxMime =
        "application/vnd.openxmlformats-officedocument.wordprocessingml.document";

    /// <inheritdoc/>
    public bool CanParse(string mimeType)
        => mimeType.StartsWith(DocxMime, StringComparison.OrdinalIgnoreCase)
        || mimeType.StartsWith("application/msword", StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc/>
    public Task<ParsedDocument> ParseAsync(
        Stream content, string? sourceUri = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        // Copy to MemoryStream — OpenXml requires a seekable stream.
        var ms = new MemoryStream();
        content.CopyTo(ms);
        ms.Position = 0;

        using var wordDoc = WordprocessingDocument.Open(ms, isEditable: false);
        var body = wordDoc.MainDocumentPart?.Document?.Body;
        if (body is null)
            return Task.FromResult(new ParsedDocument("Document", string.Empty, []));

        var sections    = new List<DocumentSection>();
        string? heading = null;
        var buffer      = new System.Text.StringBuilder();
        var fullText    = new System.Text.StringBuilder();

        foreach (var para in body.Elements<Paragraph>())
        {
            ct.ThrowIfCancellationRequested();

            var style = para.ParagraphProperties?.ParagraphStyleId?.Val?.Value ?? "";
            var text  = string.Concat(para.Descendants<Text>().Select(t => t.Text));
            if (string.IsNullOrWhiteSpace(text)) continue;

            fullText.AppendLine(text);

            if (style.StartsWith("Heading", StringComparison.OrdinalIgnoreCase))
            {
                var existing = buffer.ToString().Trim();
                if (!string.IsNullOrWhiteSpace(existing))
                {
                    sections.Add(new DocumentSection(existing, heading));
                    buffer.Clear();
                }
                heading = text;
            }
            else
            {
                buffer.AppendLine(text);
            }
        }

        var remaining = buffer.ToString().Trim();
        if (!string.IsNullOrWhiteSpace(remaining))
            sections.Add(new DocumentSection(remaining, heading));

        var title = ExtractTitle(wordDoc, sourceUri);
        return Task.FromResult(new ParsedDocument(title, fullText.ToString().Trim(), sections));
    }

    private static string ExtractTitle(WordprocessingDocument doc, string? sourceUri)
    {
        var coreProps = doc.PackageProperties;
        if (!string.IsNullOrWhiteSpace(coreProps.Title))
            return coreProps.Title!;
        return sourceUri is not null ? Path.GetFileNameWithoutExtension(sourceUri) : "Document";
    }
}
