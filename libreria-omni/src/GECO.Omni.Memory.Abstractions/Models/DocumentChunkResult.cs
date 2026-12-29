namespace GECO.Omni.Memory;

/// <summary>
/// A flat representation of a single document chunk returned by cross-document operations.
/// Carries enough context to identify both the chunk and its source document without
/// additional lookups.
/// </summary>
/// <param name="ChunkId">Identifier of the underlying <see cref="MemoryItem"/>.</param>
/// <param name="DocumentId">Identifier of the parent <see cref="DocumentRecord"/>.</param>
/// <param name="DocumentTitle">Display title of the source document.</param>
/// <param name="DocumentSourceUri">Optional URI from which the document was ingested.</param>
/// <param name="Text">Plain text of the chunk.</param>
/// <param name="Score">Relevance score (0–1) relative to the originating query.</param>
public sealed record DocumentChunkResult(
    string ChunkId,
    string DocumentId,
    string DocumentTitle,
    string? DocumentSourceUri,
    string Text,
    double Score);
