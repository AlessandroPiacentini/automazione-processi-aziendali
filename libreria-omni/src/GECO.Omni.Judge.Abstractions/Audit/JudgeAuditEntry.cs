namespace GECO.Omni.Judge;

/// <summary>
/// Voce immutabile dell'audit trail del Judge, registrata da <see cref="IJudgeAuditLog"/>.
/// Stesso pattern di <c>MemoryAuditEntry</c> in Memory.Abstractions.
/// </summary>
/// <param name="Timestamp">Istante dell'evento.</param>
/// <param name="TenantId">Tenant proprietario dell'evento.</param>
/// <param name="Operation">
/// Tipo di evento, es. <c>"judgment"</c> per un verdetto emesso, oppure <c>"policy.gate"</c>,
/// <c>"policy.retry"</c>, <c>"policy.escalate-human"</c>, <c>"policy.alert"</c> per un'azione di policy.
/// </param>
/// <param name="VerdictId">Verdetto a cui l'evento si riferisce, se applicabile.</param>
/// <param name="CaseId">Caso a cui l'evento si riferisce, se applicabile.</param>
/// <param name="SubjectId">Soggetto giudicato, se applicabile.</param>
/// <param name="Detail">Dettaglio testuale libero (es. la <see cref="PolicyDecision.Reason"/>).</param>
public sealed record JudgeAuditEntry(
    DateTimeOffset Timestamp,
    string TenantId,
    string Operation,
    string? VerdictId = null,
    string? CaseId = null,
    string? SubjectId = null,
    string? Detail = null);
