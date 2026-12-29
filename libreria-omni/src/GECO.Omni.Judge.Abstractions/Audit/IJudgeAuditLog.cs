namespace GECO.Omni.Judge;

/// <summary>Audit trail immutabile e append-only del Judge. Stesso pattern di <c>IMemoryAuditLog</c>.</summary>
public interface IJudgeAuditLog
{
    /// <summary>Registra l'emissione di un verdetto.</summary>
    Task RecordJudgmentAsync(JudgeAuditEntry entry, CancellationToken ct = default);

    /// <summary>Registra un'azione di policy presa su un verdetto.</summary>
    Task RecordPolicyActionAsync(JudgeAuditEntry entry, CancellationToken ct = default);
}
