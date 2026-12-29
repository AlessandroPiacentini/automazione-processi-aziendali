namespace GECO.Omni.Judge;

/// <summary>Aggregato giornaliero di costo per tenant/rubrica.</summary>
/// <param name="TenantId">Tenant proprietario.</param>
/// <param name="RubricId">Rubrica usata.</param>
/// <param name="Day">Giorno (UTC) a cui l'aggregato si riferisce.</param>
/// <param name="InputTokens">Somma dei token di input in quel giorno.</param>
/// <param name="OutputTokens">Somma dei token di output in quel giorno.</param>
public sealed record JudgeCostSummary(
    string TenantId, string RubricId, DateOnly Day, long InputTokens, long OutputTokens);

/// <summary>Porta di sola lettura per interrogare i costi aggregati dei giudizi LLM.</summary>
public interface IJudgeCostReport
{
    /// <summary>Restituisce gli aggregati giornalieri per tenant/rubrica nell'intervallo [<paramref name="from"/>, <paramref name="to"/>] (incluso).</summary>
    Task<IReadOnlyList<JudgeCostSummary>> GetDailyCostsAsync(
        string tenantId, DateOnly from, DateOnly to, CancellationToken ct = default);
}
