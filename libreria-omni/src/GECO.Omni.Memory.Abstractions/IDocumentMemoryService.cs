namespace GECO.Omni.Memory;

/// <summary>
/// High-level document ingestion and retrieval service.
/// Implementations parse, chunk, embed, and store documents as searchable memory items.
/// </summary>
public interface IDocumentMemoryService
{
    /// <summary>
    /// Ingests pre-parsed text content. Idempotent: re-ingestion by <c>SourceUri</c>
    /// replaces all existing chunks for that document.
    /// </summary>
    Task<DocumentIngestionResult> IngestAsync(
        DocumentIngestionRequest request,
        CancellationToken ct = default);

    /// <summary>
    /// Parses a binary stream via the registered <see cref="IDocumentParser"/> implementations
    /// and then ingests the resulting text.
    /// </summary>
    Task<DocumentIngestionResult> IngestStreamAsync(
        string title,
        Stream content,
        string mimeType,
        MemoryScope scope,
        string? sourceUri = null,
        string? category = null,
        IReadOnlyList<string>? tags = null,
        ChunkingOptions? chunkingPolicy = null,
        IReadOnlyDictionary<string, System.Text.Json.JsonElement>? extraMetadata = null,
        CancellationToken ct = default);

    /// <summary>Semantic search across all ingested document chunks.</summary>
    Task<IReadOnlyList<DocumentSummary>> SearchAsync(
        DocumentSearchQuery query,
        CancellationToken ct = default);

    /// <summary>Returns a document's metadata record, or <see langword="null"/> if not found.</summary>
    Task<DocumentRecord?> GetDocumentAsync(
        string tenantId,
        string documentId,
        CancellationToken ct = default);

    /// <summary>Deletes a document and all its memory chunks.</summary>
    Task DeleteDocumentAsync(
        string tenantId,
        string documentId,
        CancellationToken ct = default);

    /// <summary>Lists all documents for a tenant (paged).</summary>
    Task<IReadOnlyList<DocumentRecord>> ListDocumentsAsync(
        string tenantId,
        int limit = 100,
        int offset = 0,
        CancellationToken ct = default);
}
