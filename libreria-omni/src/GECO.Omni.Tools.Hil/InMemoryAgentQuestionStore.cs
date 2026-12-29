using System.Collections.Concurrent;

namespace GECO.Omni.Tools.Hil;

/// <summary>
/// Reference in-memory implementation of <see cref="IAgentQuestionStore"/>.
/// Suitable for dev, single-process scenarios, and unit tests. State is lost on restart
/// and not shared across instances — use a persistent store (Mongo / SQL / Redis) for
/// production, multi-instance, or restart-resilient flows.
/// </summary>
public sealed class InMemoryAgentQuestionStore : IAgentQuestionStore
{
    private readonly TimeProvider _time;

    /// <summary>Crea l'oggetto sull'orologio dato (default: quello di sistema).</summary>
    public InMemoryAgentQuestionStore(TimeProvider? time = null) { _time = time ?? TimeProvider.System; }

    // La chiave comprende il tenant: lo stesso QuestionId in due tenant sono due domande distinte e nessuna lettura le incrocia.
    private readonly ConcurrentDictionary<(string Tenant, string Id), AgentQuestion> _byId = new();

    public Task UpsertAsync(AgentQuestion question, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(question.TenantId);
        _byId[(question.TenantId, question.QuestionId)] = question;
        return Task.CompletedTask;
    }

    private IEnumerable<AgentQuestion> Of(string tenantId) => _byId.Where(kv => kv.Key.Tenant == tenantId).Select(kv => kv.Value);

    public Task<AgentQuestion?> GetAsync(string tenantId, string questionId, CancellationToken ct = default) =>
        Task.FromResult(_byId.TryGetValue((tenantId, questionId), out var q) ? q : null);

    public Task<AgentQuestion?> GetByCallIdAsync(string tenantId, string toolCallId, CancellationToken ct = default) =>
        Task.FromResult(Of(tenantId).FirstOrDefault(q => q.ToolCallId == toolCallId));

    public Task<AgentQuestion?> GetByTraceIdAsync(string tenantId, string traceId, CancellationToken ct = default) =>
        Task.FromResult(Of(tenantId).FirstOrDefault(q => q.TraceId == traceId));

    public Task<IReadOnlyList<AgentQuestion>> GetPendingByTaskAsync(string tenantId, string taskId, CancellationToken ct = default)
    {
        IReadOnlyList<AgentQuestion> list = Of(tenantId)
            .Where(q => q.TaskId == taskId && q.Status == AgentQuestionStatus.Pending)
            .ToList();
        return Task.FromResult(list);
    }

    public Task<IReadOnlyList<AgentQuestion>> GetExpiredAsync(DateTimeOffset before, CancellationToken ct = default)
    {
        IReadOnlyList<AgentQuestion> list = _byId.Values // tutti i tenant: è il lavoro del worker di scadenza
            .Where(q => q.Status == AgentQuestionStatus.Pending && q.ExpiresAt <= before)
            .ToList();
        return Task.FromResult(list);
    }

    public Task SetAnsweredAsync(string tenantId, string questionId, string answer, string answeredBy, CancellationToken ct = default)
    {
        if (_byId.TryGetValue((tenantId, questionId), out var q) && q.Status == AgentQuestionStatus.Pending)
        {
            q.Status     = AgentQuestionStatus.Answered;
            q.Answer     = answer;
            q.AnsweredBy = answeredBy;
            q.AnsweredAt = _time.GetUtcNow();
        }
        return Task.CompletedTask;
    }

    public Task SetExpiredAsync(string tenantId, string questionId, CancellationToken ct = default)
    {
        if (_byId.TryGetValue((tenantId, questionId), out var q) && q.Status == AgentQuestionStatus.Pending)
            q.Status = AgentQuestionStatus.Expired;
        return Task.CompletedTask;
    }
}
