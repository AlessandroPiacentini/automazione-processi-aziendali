namespace GECO.Omni.Memory;

/// <summary>
/// Generates a hypothetical document that would answer a query (HyDE technique).
/// The embedding of this hypothetical document is used instead of the raw query embedding,
/// moving the query vector closer to the space of actual documents.
/// </summary>
/// <remarks>
/// The default implementation <c>OmniHydeGenerator</c> lives in
/// <c>GECO.Omni.Memory.Consolidation</c> and uses <c>IAgentOrchestratorFactory</c>.
/// When no implementation is registered, the HyDE expansion step is silently skipped
/// even if <see cref="MemoryQuery.UseHyde"/> is <see langword="true"/>.
/// </remarks>
public interface IHydeGenerator
{
    /// <summary>
    /// Returns a 2–4 sentence hypothetical document that would answer <paramref name="query"/>.
    /// </summary>
    /// <param name="query">The original user query to expand.</param>
    /// <param name="systemPrompt">Optional override for the generation system prompt.</param>
    /// <param name="ct">Cancellation token.</param>
    Task<string> GenerateAsync(
        string query,
        string? systemPrompt = null,
        CancellationToken ct = default);
}
