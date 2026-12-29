namespace GECO.Omni.Judge;

/// <summary>Evento di costo per un giudizio LLM: token in/out di una singola chiamata (da <c>AiUsage</c>).</summary>
/// <param name="TenantId">Tenant a cui addebitare il costo.</param>
/// <param name="RubricId">Rubrica usata, per l'aggregazione dei costi per rubrica.</param>
/// <param name="InputTokens">Token di input della chiamata LLM.</param>
/// <param name="OutputTokens">Token di output della chiamata LLM.</param>
/// <param name="Timestamp">Istante della chiamata.</param>
public sealed record JudgeCost(
    string TenantId,
    string RubricId,
    int InputTokens,
    int OutputTokens,
    DateTimeOffset Timestamp);
