namespace GECO.Omni.Memory.Documents.Parsers;

/// <summary>
/// Parses <c>text/plain</c> streams. Splits on blank lines to produce sections.
/// </summary>
public sealed class PlainTextDocumentParser : IDocumentParser
{
    /// <inheritdoc/>
    public bool CanParse(string mimeType)
        => mimeType.StartsWith("text/plain", StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc/>
    public async Task<ParsedDocument> ParseAsync(
        Stream content, string? sourceUri = null, CancellationToken ct = default)
    {
        using var reader = new StreamReader(content, leaveOpen: true);
        var fullText = await reader.ReadToEndAsync(ct).ConfigureAwait(false);

        var title    = ExtractTitle(fullText, sourceUri);
        var sections = SplitSections(fullText);

        return new ParsedDocument(title, fullText, sections);
    }

    private static string ExtractTitle(string text, string? sourceUri)
    {
        // Use first non-empty line as title, or derive from sourceUri.
        var firstLine = text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                            .FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(firstLine) && firstLine.Length <= 120)
            return firstLine;
        if (sourceUri is not null)
            return Path.GetFileNameWithoutExtension(sourceUri);
        return "Document";
    }

    private static IReadOnlyList<DocumentSection> SplitSections(string text)
    {
        var sections = new List<DocumentSection>();
        // Split on two or more consecutive newlines.
        var paragraphs = System.Text.RegularExpressions.Regex.Split(text.Trim(), @"\n{2,}");
        foreach (var para in paragraphs)
        {
            var trimmed = para.Trim();
            if (!string.IsNullOrWhiteSpace(trimmed))
                sections.Add(new DocumentSection(trimmed));
        }
        return sections;
    }
}
