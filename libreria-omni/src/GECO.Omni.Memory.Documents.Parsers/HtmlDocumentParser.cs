using HtmlAgilityPack;

namespace GECO.Omni.Memory.Documents.Parsers;

/// <summary>
/// Parses <c>text/html</c> streams using HtmlAgilityPack.
/// </summary>
public sealed class HtmlDocumentParser : IDocumentParser
{
    /// <inheritdoc/>
    public bool CanParse(string mimeType)
        => mimeType.StartsWith("text/html", StringComparison.OrdinalIgnoreCase)
        || mimeType.StartsWith("application/xhtml", StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc/>
    public async Task<ParsedDocument> ParseAsync(
        Stream content, string? sourceUri = null, CancellationToken ct = default)
    {
        using var reader   = new StreamReader(content, leaveOpen: true);
        var html           = await reader.ReadToEndAsync(ct).ConfigureAwait(false);

        var doc = new HtmlDocument();
        doc.LoadHtml(html);

        var title    = ExtractTitle(doc, sourceUri);
        var fullText = ExtractText(doc.DocumentNode);
        var sections = ExtractSections(doc);

        return new ParsedDocument(title, fullText, sections);
    }

    private static string ExtractTitle(HtmlDocument doc, string? sourceUri)
    {
        var titleNode = doc.DocumentNode.SelectSingleNode("//title");
        if (titleNode is not null && !string.IsNullOrWhiteSpace(titleNode.InnerText))
            return HtmlEntity.DeEntitize(titleNode.InnerText.Trim());

        var h1 = doc.DocumentNode.SelectSingleNode("//h1");
        if (h1 is not null && !string.IsNullOrWhiteSpace(h1.InnerText))
            return HtmlEntity.DeEntitize(h1.InnerText.Trim());

        return sourceUri is not null ? Path.GetFileNameWithoutExtension(sourceUri) : "Document";
    }

    private static string ExtractText(HtmlNode node)
    {
        // Remove script and style nodes.
        foreach (var n in node.Descendants("script").ToList()) n.Remove();
        foreach (var n in node.Descendants("style").ToList())  n.Remove();
        return HtmlEntity.DeEntitize(node.InnerText)
            .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(l => !string.IsNullOrWhiteSpace(l))
            .Aggregate(new System.Text.StringBuilder(), (sb, l) => sb.AppendLine(l))
            .ToString()
            .Trim();
    }

    private static IReadOnlyList<DocumentSection> ExtractSections(HtmlDocument doc)
    {
        var sections  = new List<DocumentSection>();
        var headings  = doc.DocumentNode.SelectNodes("//h1|//h2|//h3|//h4|//h5|//h6");
        if (headings is null || headings.Count == 0)
        {
            // No headings — single section.
            var text = ExtractText(doc.DocumentNode);
            if (!string.IsNullOrWhiteSpace(text))
                sections.Add(new DocumentSection(text));
            return sections;
        }

        foreach (var heading in headings)
        {
            var headingText = HtmlEntity.DeEntitize(heading.InnerText.Trim());
            var sb          = new System.Text.StringBuilder();

            // Collect sibling text nodes until the next heading.
            var sibling = heading.NextSibling;
            while (sibling is not null && !IsHeading(sibling))
            {
                var t = ExtractText(sibling);
                if (!string.IsNullOrWhiteSpace(t))
                    sb.AppendLine(t);
                sibling = sibling.NextSibling;
            }

            var body = sb.ToString().Trim();
            if (!string.IsNullOrWhiteSpace(body))
                sections.Add(new DocumentSection(body, headingText));
        }

        return sections;
    }

    private static bool IsHeading(HtmlNode node) =>
        node.NodeType == HtmlNodeType.Element &&
        node.Name is "h1" or "h2" or "h3" or "h4" or "h5" or "h6";
}
