namespace GECO.Omni.Memory;

/// <summary>
/// Parameters passed to <see cref="IDocumentChunker"/> to control splitting behaviour.
/// Used as the value of <see cref="MemoryItemDraft.ChunkingPolicy"/>;
/// a non-null policy activates chunking in the write pipeline.
/// </summary>
/// <param name="MaxTokens">
/// Target maximum token count per chunk (approximate — measured in word-like units).
/// Default <c>512</c>.
/// </param>
/// <param name="OverlapTokens">
/// Tokens shared between consecutive chunks to preserve context continuity.
/// Default <c>64</c>.
/// </param>
/// <param name="Strategy">Splitting algorithm. Default <see cref="DocumentChunkingStrategy.Recursive"/>.</param>
public sealed record ChunkingOptions(
    int MaxTokens = 512,
    int OverlapTokens = 64,
    DocumentChunkingStrategy Strategy = DocumentChunkingStrategy.Recursive);
