namespace GECO.Omni.Judge;

/// <summary>Filtri per l'interrogazione storica dei verdetti via <see cref="IVerdictStore.QueryAsync"/>.</summary>
/// <param name="TenantId">Tenant proprietario. Obbligatorio (multi-tenancy by design).</param>
/// <param name="SubjectId">Filtro sul soggetto giudicato.</param>
/// <param name="RubricId">Filtro sulla rubrica usata.</param>
/// <param name="Outcome">Filtro sull'esito complessivo.</param>
/// <param name="From">Limite inferiore (incluso) su <see cref="Verdict.IssuedAt"/>.</param>
/// <param name="To">Limite superiore (incluso) su <see cref="Verdict.IssuedAt"/>.</param>
/// <param name="Limit">Numero massimo di risultati.</param>
public sealed record VerdictQuery(
    string TenantId,
    string? SubjectId = null,
    string? RubricId = null,
    VerdictOutcome? Outcome = null,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null,
    int Limit = 100);
