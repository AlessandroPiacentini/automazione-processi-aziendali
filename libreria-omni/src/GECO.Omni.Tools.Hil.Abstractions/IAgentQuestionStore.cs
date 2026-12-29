namespace GECO.Omni.Tools.Hil;

/// <summary>
/// Persistent store for agent questions awaiting human answers. Consumer-provided.
/// A built-in <see cref="InMemoryAgentQuestionStore"/> is available for single-process
/// scenarios (dev / tests). For production / multi-instance / restart-resilient flows,
/// supply your own (Mongo, SQL, Redis, ...).
/// <para>
/// <b>Il tenant è nelle firme.</b> Ogni lettura e ogni scrittura per identificativo riceve il <c>tenantId</c> e non
/// vede le domande degli altri tenant: un id indovinato o rubato non apre la domanda di un altro. Fa eccezione
/// <see cref="GetExpiredAsync"/>, che serve al worker di scadenza e per definizione scorre tutti i tenant.
/// </para>
/// </summary>
public interface IAgentQuestionStore
{
    Task UpsertAsync(AgentQuestion question, CancellationToken ct = default);
    Task<AgentQuestion?> GetAsync(string tenantId, string questionId, CancellationToken ct = default);
    Task<AgentQuestion?> GetByCallIdAsync(string tenantId, string toolCallId, CancellationToken ct = default);
    Task<AgentQuestion?> GetByTraceIdAsync(string tenantId, string traceId, CancellationToken ct = default);
    Task<IReadOnlyList<AgentQuestion>> GetPendingByTaskAsync(string tenantId, string taskId, CancellationToken ct = default);
    Task<IReadOnlyList<AgentQuestion>> GetExpiredAsync(DateTimeOffset before, CancellationToken ct = default);
    Task SetAnsweredAsync(string tenantId, string questionId, string answer, string answeredBy, CancellationToken ct = default);
    Task SetExpiredAsync(string tenantId, string questionId, CancellationToken ct = default);
}
