namespace GECO.Omni.Memory;

/// <summary>
/// Splits a long text into overlapping <see cref="TextChunk"/> segments suitable for
/// embedding and individual storage as <see cref="MemoryItem"/> records.
/// </summary>
public interface IDocumentChunker
{
    /// <summary>
    /// Splits <paramref name="text"/> into chunks according to <paramref name="options"/>.
    /// Always returns at least one chunk (the original text if short enough).
    /// This is a synchronous, CPU-bound operation — no async required.
    /// </summary>
    IReadOnlyList<TextChunk> Chunk(string text, ChunkingOptions options);
}
