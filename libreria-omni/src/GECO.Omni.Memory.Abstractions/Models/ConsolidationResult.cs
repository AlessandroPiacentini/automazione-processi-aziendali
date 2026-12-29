namespace GECO.Omni.Memory;

/// <summary>
/// Outcome of a <see cref="IMemoryConsolidator.ConsolidateAsync"/> call.
/// </summary>
/// <param name="ItemsExtracted">Total facts extracted from the conversation by the LLM.</param>
/// <param name="ItemsInserted">Facts newly inserted into the store.</param>
/// <param name="ItemsMerged">Facts that were merged with an existing near-duplicate.</param>
/// <param name="ItemsSuperseded">Existing facts that were superseded by new ones.</param>
/// <param name="Elapsed">Total time taken by the consolidation pipeline.</param>
/// <param name="EstimatedCost">Approximate USD cost of the LLM call, when available.</param>
public sealed record ConsolidationResult(
    int ItemsExtracted,
    int ItemsInserted,
    int ItemsMerged,
    int ItemsSuperseded,
    TimeSpan Elapsed,
    decimal? EstimatedCost)
{
    /// <summary>
    /// Sentinel result returned when a run has already been consolidated (idempotency guard).
    /// </summary>
    public static readonly ConsolidationResult AlreadyDone =
        new(0, 0, 0, 0, TimeSpan.Zero, null);
}
