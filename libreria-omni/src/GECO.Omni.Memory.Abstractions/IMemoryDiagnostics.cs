namespace GECO.Omni.Memory;

/// <summary>
/// Diagnostic and observability API for the memory subsystem.
/// Consumers may expose these methods via a REST endpoint for admin tooling.
/// </summary>
public interface IMemoryDiagnostics
{
    /// <summary>
    /// Returns the aggregated health status of all memory subsystem components.
    /// </summary>
    Task<MemoryHealthStatus> GetHealthAsync(CancellationToken ct = default);

    /// <summary>
    /// Returns aggregated statistics for a specific tenant's memory store.
    /// </summary>
    Task<TenantMemoryStats> GetTenantStatsAsync(string tenantId, CancellationToken ct = default);

    /// <summary>
    /// Executes a recall query in explain mode: returns both the results that pass the
    /// post-filter and the candidates that were excluded, with the reason for exclusion.
    /// Use for debugging recall quality.
    /// </summary>
    Task<IReadOnlyList<MemoryRecallResult>> ExplainRecallAsync(MemoryQuery query, CancellationToken ct = default);

    /// <summary>
    /// Replays the consolidation pipeline for a completed run using a different prompt template.
    /// This is a dry-run — no items are written to the store.
    /// Use to iterate on the distillation prompt without re-running the agent.
    /// </summary>
    /// <param name="runId">Id of the run to replay.</param>
    /// <param name="overridePromptTemplate">
    /// Optional replacement prompt template. When <see langword="null"/>, the current configured template is used.
    /// </param>
    /// <param name="ct">Cancellation token.</param>
    Task<ConsolidationResult> ReplayConsolidationAsync(
        string runId, string? overridePromptTemplate = null, CancellationToken ct = default);
}
