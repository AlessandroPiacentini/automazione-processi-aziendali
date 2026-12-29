using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace GECO.Omni.Memory.Documents.Parsers;

/// <summary>
/// Parses <c>text/markdown</c> streams using Markdig.
/// Extracts sections from headings; falls back to paragraph-based splitting.
/// </summary>
public sealed class MarkdownDocumentParser : IDocumentParser
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UseAdvancedExtensions()
        .Build();

    /// <inheritdoc/>
    public bool CanParse(string mimeType)
        => mimeType.StartsWith("text/markdown", StringComparison.OrdinalIgnoreCase)
        || mimeType.StartsWith("text/x-markdown", StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc/>
    public async Task<ParsedDocument> ParseAsync(
        Stream content, string? sourceUri = null, CancellationToken ct = default)
    {
        using var reader = new StreamReader(content, leaveOpen: true);
        var markdown = await reader.ReadToEndAsync(ct).ConfigureAwait(false);

        var document = Markdown.Parse(markdown, Pipeline);
        var plainText = Markdown.ToPlainText(markdown, Pipeline);

        var title    = ExtractTitle(document, sourceUri);
        var sections = ExtractSections(document, markdown);

        return new ParsedDocument(title, plainText, sections);
    }

    private static string ExtractTitle(MarkdownDocument doc, string? sourceUri)
    {
        // First H1 heading is the title.
        var h1 = doc.OfType<HeadingBlock>().FirstOrDefault(h => h.Level == 1);
        if (h1 is not null)
        {
            var inline = h1.Inline?.OfType<LiteralInline>().FirstOrDefault();
            if (inline is not null)
                return inline.Content.ToString();
        }
        return sourceUri is not null ? Path.GetFileNameWithoutExtension(sourceUri) : "Document";
    }

    private static IReadOnlyList<DocumentSection> ExtractSections(
        MarkdownDocument doc, string rawMarkdown)
    {
        var sections    = new List<DocumentSection>();
        string? heading = null;
        var buffer      = new System.Text.StringBuilder();

        foreach (var block in doc)
        {
            if (block is HeadingBlock hb)
            {
                // Flush previous section.
                var text = buffer.ToString().Trim();
                if (!string.IsNullOrWhiteSpace(text))
                {
                    sections.Add(new DocumentSection(text, heading));
                    buffer.Clear();
                }
                heading = hb.Inline?.OfType<LiteralInline>().FirstOrDefault()?.Content.ToString();
            }
            else
            {
                // Collect plain text of the block.
                var slice = rawMarkdown.AsSpan(block.Span.Start, block.Span.Length).ToString();
                buffer.AppendLine(Markdown.ToPlainText(slice, Pipeline).Trim());
            }
        }

        var remaining = buffer.ToString().Trim();
        if (!string.IsNullOrWhiteSpace(remaining))
            sections.Add(new DocumentSection(remaining, heading));

        return sections;
    }
}
