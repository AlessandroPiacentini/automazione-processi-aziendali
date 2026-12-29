namespace GECO.Omni.Memory;

/// <summary>
/// One document's contribution to a search result. Groups the top-scoring chunks
/// from the same source document.
/// </summary>
public sealed record DocumentSummary(
    string DocumentId,
    string Title,
    string? SourceUri,
    IReadOnlyList<MemoryRecallResult> TopChunks);
