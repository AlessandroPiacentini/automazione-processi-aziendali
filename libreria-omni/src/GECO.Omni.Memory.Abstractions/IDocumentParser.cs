namespace GECO.Omni.Memory;

/// <summary>
/// Converts a binary document stream into structured text.
/// Implementations live in <c>Memory.Documents.Parsers</c>.
/// </summary>
public interface IDocumentParser
{
    /// <summary>Returns true when this parser supports the given MIME type.</summary>
    bool CanParse(string mimeType);

    /// <summary>Parses the stream into a <see cref="ParsedDocument"/>.</summary>
    Task<ParsedDocument> ParseAsync(
        Stream content,
        string? sourceUri = null,
        CancellationToken ct = default);
}
