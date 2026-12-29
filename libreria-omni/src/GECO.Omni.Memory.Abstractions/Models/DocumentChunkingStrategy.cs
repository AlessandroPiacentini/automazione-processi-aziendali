namespace GECO.Omni.Memory;

/// <summary>Algorithm used by <see cref="IDocumentChunker"/> to split a text into chunks.</summary>
public enum DocumentChunkingStrategy
{
    /// <summary>Fixed-size windows with token overlap. Fast, predictable chunk boundaries.</summary>
    Fixed,

    /// <summary>
    /// Splits on paragraph → sentence → character boundaries in order, targeting
    /// <see cref="ChunkingOptions.MaxTokens"/>. Default — best balance of quality and speed.
    /// </summary>
    Recursive,

    /// <summary>
    /// Splits where the topic changes (requires embedding; higher quality, higher cost).
    /// Not yet implemented — falls back to <see cref="Recursive"/>.
    /// </summary>
    Semantic,
}
