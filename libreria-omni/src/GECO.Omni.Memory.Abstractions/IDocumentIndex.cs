namespace GECO.Omni.Memory;

/// <summary>
/// Thin CRUD port for the <c>memory_documents</c> table.
/// Tracks document-level metadata; the actual content lives as <see cref="MemoryItem"/>
/// chunks with a <c>document_id</c> metadata key.
/// </summary>
public interface IDocumentIndex
{
    /// <summary>Returns the document record with the given id, or <see langword="null"/> if not found.</summary>
    Task<DocumentRecord?> GetByIdAsync(
        string tenantId,
        string documentId,
        CancellationToken ct = default);

    /// <summary>Returns the first document record with a matching <c>source_uri</c>, or <see langword="null"/>.</summary>
    Task<DocumentRecord?> FindBySourceUriAsync(
        string tenantId,
        string sourceUri,
        CancellationToken ct = default);

    /// <summary>Inserts or updates the document record.</summary>
    Task UpsertAsync(DocumentRecord document, CancellationToken ct = default);

    /// <summary>Permanently deletes the document record.</summary>
    Task DeleteAsync(
        string tenantId,
        string documentId,
        CancellationToken ct = default);

    /// <summary>Lists all document records for a tenant (newest first, paged).</summary>
    Task<IReadOnlyList<DocumentRecord>> ListAsync(
        string tenantId,
        int limit = 100,
        int offset = 0,
        CancellationToken ct = default);
}
