namespace GECO.Omni.Memory;

/// <summary>
/// CRUD and vector-search port for the memory backend.
/// Implementations: <c>SqliteMemoryStore</c> (V1), <c>PostgresMemoryStore</c> (V2).
/// Consumers should not call this directly — use <see cref="IMemoryService"/> instead,
/// which encapsulates the write and recall pipelines.
/// </summary>
public interface IMemoryStore
{
    /// <summary>
    /// Inserts or updates a memory item in the store.
    /// On conflict (same id), updates <c>last_accessed_at</c>, <c>access_count</c>,
    /// <c>importance</c>, and <c>superseded_by</c>.
    /// </summary>
    /// <exception cref="MemoryOperationException">Thrown on storage failure.</exception>
    Task<MemoryItem> UpsertAsync(MemoryItem item, CancellationToken ct = default);

    /// <summary>
    /// Retrieves a single item by its id within the given tenant.
    /// Returns <see langword="null"/> when not found.
    /// </summary>
    Task<MemoryItem?> GetByIdAsync(string tenantId, string id, CancellationToken ct = default);

    /// <summary>
    /// Performs a vector similarity search combined with the filter constraints in <paramref name="query"/>.
    /// Results are returned unranked; the caller applies the composite score via <see cref="IRecallScorer"/>.
    /// </summary>
    /// <param name="query">Query parameters including scope, category, and metadata filters.</param>
    /// <param name="queryEmbedding">Pre-computed embedding of the query content.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<IReadOnlyList<MemoryRecallResult>> SearchAsync(
        MemoryQuery query, ReadOnlyMemory<float> queryEmbedding, CancellationToken ct = default);

    /// <summary>
    /// Marks an existing item as superseded by a newer one.
    /// </summary>
    /// <param name="tenantId">Tenant of the item to supersede.</param>
    /// <param name="id">Id of the item to mark as superseded.</param>
    /// <param name="supersededBy">Id of the newer item that supersedes it.</param>
    /// <param name="ct">Cancellation token.</param>
    Task MarkSupersededAsync(string tenantId, string id, string supersededBy, CancellationToken ct = default);

    /// <summary>
    /// Increments the access counter and updates <c>last_accessed_at</c> for an item.
    /// Called fire-and-forget by the recall pipeline.
    /// </summary>
    Task IncrementAccessAsync(string tenantId, string id, CancellationToken ct = default);

    /// <summary>
    /// Permanently deletes a single item and its embedding vector.
    /// </summary>
    Task DeleteAsync(string tenantId, string id, CancellationToken ct = default);

    /// <summary>
    /// Permanently deletes all memory items for a tenant. Used for GDPR right-to-erasure.
    /// </summary>
    Task DeleteAllForTenantAsync(string tenantId, CancellationToken ct = default);

    /// <summary>
    /// Finds items that are semantically close to the given embedding within the same scope and category.
    /// Used by the deduplication step of the write pipeline.
    /// </summary>
    /// <param name="tenantId">Tenant to search within.</param>
    /// <param name="embedding">Embedding to compare against.</param>
    /// <param name="scope">Scope to restrict the search to.</param>
    /// <param name="category">Category to restrict the search to.</param>
    /// <param name="maxDistance">Maximum cosine distance (0 = identical, 1 = orthogonal).</param>
    /// <param name="limit">Maximum number of candidates to return.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<IReadOnlyList<MemoryItem>> FindNearDuplicatesAsync(
        string tenantId,
        ReadOnlyMemory<float> embedding,
        MemoryScope scope,
        MemoryCategory category,
        double maxDistance,
        int limit,
        CancellationToken ct = default);

    /// <summary>
    /// Performs a sparse lexical search using the provided <see cref="SparseVector"/> query.
    /// Returns items ordered by dot-product score descending.
    /// Default implementation returns an empty list (dense-only stores do not support sparse search).
    /// </summary>
    /// <param name="query">Query parameters including scope and category filters.</param>
    /// <param name="sparseVector">Pre-computed sparse query vector.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<IReadOnlyList<MemoryRecallResult>> SparseSearchAsync(
        MemoryQuery query,
        SparseVector sparseVector,
        CancellationToken ct = default) => Task.FromResult<IReadOnlyList<MemoryRecallResult>>([]);

    /// <summary>
    /// Stores the sparse vector for an item. Called by the write pipeline when
    /// <see cref="ISparseEmbeddingProvider"/> is registered.
    /// Default implementation is a no-op (dense-only stores ignore sparse vectors).
    /// </summary>
    Task StoreSparseVectorAsync(
        string tenantId,
        string itemId,
        SparseVector vector,
        CancellationToken ct = default) => Task.CompletedTask;

    /// <summary>
    /// Updates the confidence score of an item without re-embedding its content.
    /// Default implementation is a no-op; override in stores that support targeted updates.
    /// </summary>
    Task UpdateConfidenceAsync(
        string tenantId,
        string id,
        double newConfidence,
        CancellationToken ct = default) => Task.CompletedTask;

    /// <summary>
    /// Returns items whose <c>confidence</c> is below <paramref name="maxConfidence"/>.
    /// Used by background maintenance sweeps to identify degraded items.
    /// Default implementation returns an empty list.
    /// </summary>
    Task<IReadOnlyList<MemoryItem>> FindLowConfidenceAsync(
        string tenantId,
        double maxConfidence,
        int limit,
        CancellationToken ct = default) => Task.FromResult<IReadOnlyList<MemoryItem>>([]);

    /// <summary>
    /// Returns memory items matching the given scope filter without requiring an embedding query.
    /// Used by admin UIs that need to list/browse items without a semantic query.
    /// </summary>
    /// <param name="scopeFilter">Scope constraints (tenant, project, user).</param>
    /// <param name="categoryFilter">Optional category inclusion/exclusion filter.</param>
    /// <param name="limit">Maximum number of items to return.</param>
    /// <param name="offset">Number of items to skip (for paging).</param>
    /// <param name="ct">Cancellation token.</param>
    Task<IReadOnlyList<MemoryItem>> ListByScopeAsync(
        MemoryScopeFilter scopeFilter,
        MemoryCategoryFilter? categoryFilter = null,
        int limit = 200,
        int offset = 0,
        CancellationToken ct = default);

    /// <summary>
    /// Finds all memory items for a tenant whose <c>metadata_json</c> contains an exact match
    /// for the given key/value pair. Used by <c>DocumentMemoryService</c> to locate all chunks
    /// belonging to a document (<c>document_id</c> key).
    /// Default implementation returns an empty list; override in stores that support JSON queries.
    /// </summary>
    Task<IReadOnlyList<MemoryItem>> FindByMetadataAsync(
        string tenantId,
        string metadataKey,
        string metadataValue,
        CancellationToken ct = default) => Task.FromResult<IReadOnlyList<MemoryItem>>([]);
}
