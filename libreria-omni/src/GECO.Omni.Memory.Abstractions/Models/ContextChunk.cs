namespace GECO.Omni.Memory;

/// <summary>
/// A single chunk entry in a <see cref="CrossDocumentContext"/>.
/// Carries full provenance so an LLM prompt can cite the source.
/// </summary>
/// <param name="ChunkId">Identifier of the underlying <see cref="MemoryItem"/>.</param>
/// <param name="DocumentId">Identifier of the parent document.</param>
/// <param name="DocumentTitle">Display title of the source document.</param>
/// <param name="DocumentSourceUri">Optional URI from which the document was ingested.</param>
/// <param name="SectionTitle">Heading or section name, if the parser extracted one.</param>
/// <param name="Text">Plain text of the chunk.</param>
/// <param name="Score">Relevance score (0–1) relative to the query.</param>
public sealed record ContextChunk(
    string ChunkId,
    string DocumentId,
    string DocumentTitle,
    string? DocumentSourceUri,
    string? SectionTitle,
    string Text,
    double Score);
