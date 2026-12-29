namespace GECO.Omni.Memory;

/// <summary>
/// High-level memory API for consumers.
/// Encapsulates the write pipeline (embed → dedup → supersede → store → audit)
/// and the recall pipeline (embed query → search → score → filter → log).
/// This is the primary entry point for consumers.
/// </summary>
public interface IMemoryService
{
    /// <summary>
    /// Stores a new memory item, running the full write pipeline.
    /// When a near-duplicate already exists and merge-on-dedup is enabled,
    /// the existing item is updated and returned instead of inserting a new one.
    /// </summary>
    /// <param name="draft">The draft item to persist.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>
    /// A <see cref="MemoryWriteResult"/> carrying the outcome kind and the resulting item.
    /// When <see cref="WriteOutcome.Merged"/>, the returned item is the existing one that was updated.
    /// </returns>
    /// <exception cref="MemoryEmbeddingException">Thrown when embedding fails.</exception>
    /// <exception cref="MemoryOperationException">Thrown on storage failure.</exception>
    Task<MemoryWriteResult> RememberAsync(MemoryItemDraft draft, CancellationToken ct = default);

    /// <summary>
    /// Performs a semantic recall query and returns the top-scoring items.
    /// Access tracking is performed fire-and-forget for each returned item.
    /// </summary>
    /// <param name="query">Query parameters including scope, category filters, and scoring config.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>Ranked list of recall results, at most <see cref="MemoryQuery.TopK"/> entries.</returns>
    /// <exception cref="MemoryEmbeddingException">Thrown when query embedding fails.</exception>
    Task<IReadOnlyList<MemoryRecallResult>> RecallAsync(MemoryQuery query, CancellationToken ct = default);

    /// <summary>
    /// Permanently deletes a memory item.
    /// </summary>
    /// <param name="tenantId">Tenant that owns the item.</param>
    /// <param name="id">Id of the item to delete.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <exception cref="MemoryNotFoundException">Thrown when the item does not exist.</exception>
    Task ForgetAsync(string tenantId, string id, CancellationToken ct = default);

    /// <summary>
    /// Retrieves a single item by id. Returns <see langword="null"/> when not found.
    /// </summary>
    Task<MemoryItem?> GetByIdAsync(string tenantId, string id, CancellationToken ct = default);

    /// <summary>
    /// Records usage feedback for a previously recalled item and adjusts its confidence score.
    /// Confidence deltas are configured in <c>MemoryCoreOptions.Feedback</c>:
    /// <c>Correct +0.05</c>, <c>Wrong -0.15</c>, <c>Irrelevant -0.05</c>, <c>Outdated -0.10</c>.
    /// Confidence is clamped to [0, 1] after the delta is applied.
    /// </summary>
    /// <param name="tenantId">Tenant that owns the item.</param>
    /// <param name="itemId">Id of the item that was recalled.</param>
    /// <param name="outcome">Observed quality outcome.</param>
    /// <param name="sourceRunId">Optional agent run id for traceability.</param>
    /// <param name="ct">Cancellation token.</param>
    Task RecordFeedbackAsync(
        string tenantId,
        string itemId,
        MemoryFeedbackOutcome outcome,
        string? sourceRunId = null,
        CancellationToken ct = default);
}
