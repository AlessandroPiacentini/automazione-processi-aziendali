using System.Text.Json;

namespace GECO.Omni.Workforce;

/// <summary>
/// L'audit di Workforce (doc 09): append-only, una catena di hash per tenant, verificabile (<c>/audit verify</c>, NFR-007).
/// Ogni componente scrive qui; nessuno legge da qui per decidere qualcosa di sicurezza.
/// </summary>
public interface IWorkforceAudit
{
    /// <summary>Registra l'evento. Lancia solo per un guasto di persistenza: chi non riesce ad auditare non procede.</summary>
    ValueTask<string> AppendAsync(WorkforceAuditEvent auditEvent, CancellationToken ct = default);

    /// <summary>Ricalcola la catena del tenant e i dettagli di ogni evento.</summary>
    ValueTask<AuditVerification> VerifyAsync(string tenant, CancellationToken ct = default);

    /// <summary>Gli eventi di una trace, in ordine.</summary>
    ValueTask<IReadOnlyList<RecordedAuditEvent>> GetTraceAsync(string tenant, string traceId, CancellationToken ct = default);

    /// <summary>Gli ultimi <paramref name="take"/> eventi del tenant, dal più recente.</summary>
    ValueTask<IReadOnlyList<RecordedAuditEvent>> GetRecentAsync(string tenant, int take, CancellationToken ct = default);
}

/// <summary>Un evento di audit (doc 09 §2).</summary>
/// <param name="Tenant">Partizione.</param>
/// <param name="Actor"><c>ceo</c>, <c>agent:&lt;id&gt;</c>, <c>system:&lt;componente&gt;</c>.</param>
/// <param name="Type">Tipo (<c>tool.blocked</c>, <c>message.sent</c>, …): vedi <see cref="AuditEventTypes"/>.</param>
/// <param name="SubjectKind">Su cosa: <c>task</c>, <c>message</c>, <c>agent</c>, <c>tool</c>, <c>approval</c>, …</param>
/// <param name="SubjectId">Id del soggetto.</param>
/// <param name="TraceId">Trace, se c'è.</param>
/// <param name="SpanId">Span, se c'è.</param>
/// <param name="Data">Dettagli (già redatti da chi scrive o dall'audit stesso).</param>
/// <param name="Decision">Decision record, se c'è.</param>
/// <param name="Usage">Token, se l'evento li riporta.</param>
/// <param name="Outcome">Esito sintetico (<c>ok</c>, <c>denied</c>, <c>error</c>, …).</param>
public sealed record WorkforceAuditEvent(
    string Tenant,
    string Actor,
    string Type,
    string SubjectKind,
    string SubjectId,
    string? TraceId = null,
    string? SpanId = null,
    JsonElement? Data = null,
    DecisionRecord? Decision = null,
    TokenUsage? Usage = null,
    string Outcome = "ok");

/// <summary>Interrogazione dell'audit per intervallo di tempo (report giornalieri e settimanali): sola lettura.</summary>
public interface IAuditQuery
{
    /// <summary>Gli eventi del tenant con timestamp in [<paramref name="from"/>, <paramref name="to"/>), dal più vecchio.</summary>
    /// <param name="tenant">Il tenant.</param>
    /// <param name="from">Inizio incluso.</param>
    /// <param name="to">Fine esclusa.</param>
    /// <param name="ct">Annullamento.</param>
    ValueTask<IReadOnlyList<RecordedAuditEvent>> GetRangeAsync(string tenant, DateTimeOffset from, DateTimeOffset to, CancellationToken ct = default);
}

/// <summary>Un evento letto dall'audit.</summary>
/// <param name="EventId">Id assegnato dall'audit.</param>
/// <param name="Timestamp">Quando è stato scritto.</param>
/// <param name="Event">L'evento.</param>
public sealed record RecordedAuditEvent(string EventId, DateTimeOffset Timestamp, WorkforceAuditEvent Event);

/// <summary>Esito di una verifica.</summary>
/// <param name="Intact">Vero se catena e dettagli tornano.</param>
/// <param name="Events">Eventi controllati.</param>
/// <param name="Problem">Il primo problema trovato.</param>
public sealed record AuditVerification(bool Intact, int Events, string? Problem);

/// <summary>I tipi di evento di audit usati dal codice (doc 09 §2).</summary>
public static class AuditEventTypes
{
#pragma warning disable CS1591 // nomi autoesplicativi, elenco del doc 09 §2
    public const string MessageSent = "message.sent";
    public const string MessageRejected = "message.rejected";
    public const string MessageDelivered = "message.delivered";
    public const string MessageDeadLettered = "message.dead_lettered";
    public const string TaskAssigned = "task.assigned";
    public const string TaskCompleted = "task.completed";
    public const string TaskFailed = "task.failed";
    public const string ToolCalled = "tool.called";
    public const string ToolAllowed = "tool.allowed";
    public const string ToolBlocked = "tool.blocked";
    public const string ApprovalRequested = "approval.requested";
    public const string ApprovalGranted = "approval.granted";
    public const string ApprovalDenied = "approval.denied";
    public const string ApprovalModified = "approval.modified";
    public const string ApprovalExpired = "approval.expired";
    public const string ApprovalConsumed = "approval.consumed";
    public const string AskExpired = "ask.expired";
    public const string AgentProvisioned = "agent.provisioned";
    public const string AgentStateChanged = "agent.state_changed";
    public const string AgentRun = "agent.run";
    public const string BudgetThreshold = "budget.threshold";
    public const string BudgetExhausted = "budget.exhausted";
    public const string PlanUsage = "plan.usage";
    public const string SecurityAlert = "security.alert";
    public const string ConfigChanged = "config.changed";
    public const string UserMessage = "user.message";
    public const string UserCommand = "user.command";
    public const string Routed = "router.routed";
#pragma warning restore CS1591
}
