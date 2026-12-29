using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace GECO.Omni.Memory.Documents.Parsers;

/// <summary>
/// Parses <c>application/pdf</c> streams using PdfPig.
/// Each PDF page becomes one <see cref="DocumentSection"/>.
/// </summary>
public sealed class PdfDocumentParser : IDocumentParser
{
    /// <inheritdoc/>
    public bool CanParse(string mimeType)
        => mimeType.StartsWith("application/pdf", StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc/>
    public Task<ParsedDocument> ParseAsync(
        Stream content, string? sourceUri = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        // PdfPig is synchronous; buffer stream first if non-seekable.
        using var ms = new MemoryStream();
        content.CopyTo(ms);

        using var pdf      = PdfDocument.Open(ms.ToArray());
        var       sections = new List<DocumentSection>();
        var       fullText = new System.Text.StringBuilder();

        foreach (var page in pdf.GetPages())
        {
            ct.ThrowIfCancellationRequested();

            var text = string.Join(" ", page.GetWords().Select(w => w.Text)).Trim();
            if (string.IsNullOrWhiteSpace(text)) continue;

            sections.Add(new DocumentSection(text, PageNumber: page.Number));
            fullText.AppendLine(text);
        }

        var title = ExtractTitle(pdf, sourceUri);
        return Task.FromResult(new ParsedDocument(title, fullText.ToString().Trim(), sections));
    }

    private static string ExtractTitle(PdfDocument pdf, string? sourceUri)
    {
        if (!string.IsNullOrWhiteSpace(pdf.Information.Title))
            return pdf.Information.Title!;
        return sourceUri is not null ? Path.GetFileNameWithoutExtension(sourceUri) : "Document";
    }
}
