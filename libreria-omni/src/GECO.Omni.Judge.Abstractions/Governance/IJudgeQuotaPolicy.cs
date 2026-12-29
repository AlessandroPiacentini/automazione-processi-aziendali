namespace GECO.Omni.Judge;

/// <summary>
/// Governance policy che traccia il costo dei giudizi LLM ed applica una quota giornaliera per
/// tenant. V1 implementa una soft policy (warning + <c>Allowed=true</c>), coerente con
/// <c>IMemoryQuotaPolicy</c> — V2 candidato per l'hard-block.
/// </summary>
public interface IJudgeQuotaPolicy
{
    /// <summary>Verifica se il tenant è entro la quota giornaliera. In V1 sempre <c>Allowed=true</c>.</summary>
    Task<JudgeQuotaCheckResult> CheckAsync(string tenantId, CancellationToken ct = default);

    /// <summary>Registra un evento di costo per il tracking e le verifiche future.</summary>
    Task RecordCostAsync(JudgeCost cost, CancellationToken ct = default);
}
