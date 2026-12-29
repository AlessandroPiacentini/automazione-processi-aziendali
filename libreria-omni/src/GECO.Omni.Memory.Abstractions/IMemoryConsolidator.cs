namespace GECO.Omni.Memory;

/// <summary>
/// Distils memorable facts from a completed agent conversation and writes them to the memory store.
/// </summary>
public interface IMemoryConsolidator
{
    /// <summary>
    /// Analyses the conversation in <paramref name="ctx"/> and extracts facts worth storing.
    /// This operation is idempotent for the same <see cref="ConsolidationContext.RunId"/>:
    /// calling it twice for the same run returns <see cref="ConsolidationResult.AlreadyDone"/>
    /// without re-inserting facts.
    /// </summary>
    /// <param name="ctx">Context containing the conversation messages and tenant information.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>A summary of what was extracted and stored.</returns>
    /// <exception cref="MemoryOperationException">Thrown on LLM or storage failure.</exception>
    Task<ConsolidationResult> ConsolidateAsync(ConsolidationContext ctx, CancellationToken ct = default);
}
