namespace GECO.Omni.Judge;

/// <summary>Fascicolo persistente di un giudizio: soggetto, evidenze accumulate nel tempo, verdetti emessi.</summary>
/// <param name="CaseId">Identificativo univoco del caso.</param>
/// <param name="TenantId">Tenant proprietario del caso.</param>
/// <param name="Subject">Cosa viene giudicato.</param>
/// <param name="RubricId">Rubrica applicata al caso.</param>
/// <param name="Status">Stato corrente del caso.</param>
/// <param name="Evidence">Evidenze accumulate finora.</param>
/// <param name="VerdictIds">Identificativi dei verdetti emessi sul caso, in ordine cronologico.</param>
/// <param name="OpenedAt">Istante di apertura del caso.</param>
/// <param name="ClosedAt">Istante di chiusura, se il caso è chiuso.</param>
public sealed record CaseFile(
    string CaseId,
    string TenantId,
    JudgmentSubject Subject,
    string RubricId,
    CaseStatus Status,
    IReadOnlyList<Evidence> Evidence,
    IReadOnlyList<string> VerdictIds,
    DateTimeOffset OpenedAt,
    DateTimeOffset? ClosedAt);
