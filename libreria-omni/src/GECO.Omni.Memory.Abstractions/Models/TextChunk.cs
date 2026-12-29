namespace GECO.Omni.Memory;

/// <summary>
/// A single chunk produced by <see cref="IDocumentChunker"/>.
/// </summary>
/// <param name="Index">Zero-based position of this chunk within the source document.</param>
/// <param name="Text">Chunk text.</param>
/// <param name="StartChar">Inclusive start character offset in the source text.</param>
/// <param name="EndChar">Exclusive end character offset in the source text.</param>
/// <param name="SectionTitle">Optional heading or section title this chunk falls under.</param>
public sealed record TextChunk(
    int Index,
    string Text,
    int StartChar,
    int EndChar,
    string? SectionTitle = null);
