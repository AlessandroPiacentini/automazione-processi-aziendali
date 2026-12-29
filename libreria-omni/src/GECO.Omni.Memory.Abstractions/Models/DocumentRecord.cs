namespace GECO.Omni.Memory;

/// <summary>
/// Lightweight descriptor stored in <c>memory_documents</c> for each ingested document.
/// Chunk items are stored as regular <see cref="MemoryItem"/>s in the main store with a
/// <c>document_id</c> metadata key pointing back to this record.
/// </summary>
public sealed record DocumentRecord(
    string Id,
    string TenantId,
    string Title,
    string? SourceUri,
    string MimeType,
    string Category,
    string ScopeType,
    string? ProjectId,
    string? UserId,
    int ChunkCount,
    DateTime IngestedAt,
    DateTime? UpdatedAt);
