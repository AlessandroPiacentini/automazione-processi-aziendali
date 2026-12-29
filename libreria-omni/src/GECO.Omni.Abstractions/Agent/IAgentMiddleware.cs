namespace GECO.Omni.Abstractions;

/// <summary>
/// Extension point that allows external packages to enrich the agent's system prompt
/// before the first LLM call of a run.
/// <para>
/// Implementations are resolved from DI (usually as singletons or scoped) and called
/// in registration order inside <c>AgentOrchestrator.BuildSystemPromptAsync</c>.
/// Each middleware receives the accumulated prompt from the previous step and returns
/// the enriched version.
/// </para>
/// </summary>
/// <remarks>
/// Define this interface in <c>GECO.Omni.Abstractions</c> so any package can implement it
/// without depending on the Memory subsystem.
/// </remarks>
public interface IAgentMiddleware
{
    /// <summary>
    /// Called once per agent run, before the first LLM call.
    /// </summary>
    /// <param name="userMessage">The user's message that triggered this run.</param>
    /// <param name="currentSystemPrompt">The system prompt accumulated so far.</param>
    /// <param name="context">The agentic context for this run (may be null in headless agents).</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>
    /// The enriched system prompt. Return <paramref name="currentSystemPrompt"/> unchanged
    /// if no enrichment is needed.
    /// </returns>
    Task<string> EnrichSystemPromptAsync(
        string userMessage,
        string currentSystemPrompt,
        IAgenticContextProvider? context,
        CancellationToken ct);
}
