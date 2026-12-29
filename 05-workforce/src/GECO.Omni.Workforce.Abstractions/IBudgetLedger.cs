namespace GECO.Omni.Workforce;

/// <summary>La storia dei consumi giornalieri di un agente (per calibrare i budget sull'uso reale).</summary>
public interface IBudgetHistory
{
    /// <summary>I token contati per ognuno degli ultimi <paramref name="days"/> giorni, solo quelli con consumo, dal più vecchio.</summary>
    ValueTask<IReadOnlyList<long>> GetDailyHistoryAsync(AgentIdentity agent, int days, DateTimeOffset now, CancellationToken ct = default);
}

/// <summary>
/// Il consumo di token per agente e per giorno (doc 10 §2, NFR-009). Il Runner registra i token di ogni turno dal
/// runtime; il PolicyEngine legge da qui se un agente ha esaurito il budget.
/// </summary>
public interface IBudgetLedger
{
    /// <summary>Somma i token di un turno al giorno corrente dell'agente.</summary>
    ValueTask RecordAsync(AgentIdentity agent, TokenUsage usage, DateTimeOffset at, CancellationToken ct = default);

    /// <summary>Token usati dall'agente nel giorno di <paramref name="at"/> (input + output + creazione cache; la lettura dalla cache a parte).</summary>
    ValueTask<BudgetUsage> GetDailyAsync(AgentIdentity agent, DateTimeOffset at, CancellationToken ct = default);
}

/// <summary>Consumo di un giorno.</summary>
/// <param name="Tokens">Token che contano per il budget: input, output, creazione cache.</param>
/// <param name="CacheReadTokens">Letture dalla cache, contate a parte.</param>
public sealed record BudgetUsage(long Tokens, long CacheReadTokens)
{
    /// <summary>Niente.</summary>
    public static BudgetUsage Zero { get; } = new(0, 0);
}
