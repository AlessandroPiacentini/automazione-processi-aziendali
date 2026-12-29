namespace GECO.Omni.Judge;

/// <summary>Persistenza dei verdetti. Backend in Judge.Storage.* (es. <c>SqliteVerdictStore</c>).</summary>
public interface IVerdictStore
{
    /// <summary>Persiste un verdetto (e i suoi findings).</summary>
    Task<Verdict> SaveAsync(Verdict verdict, CancellationToken ct = default);

    /// <summary>Recupera un verdetto per id. Restituisce null se non esiste (o non appartiene al tenant).</summary>
    Task<Verdict?> GetByIdAsync(string tenantId, string verdictId, CancellationToken ct = default);

    /// <summary>Interroga lo storico dei verdetti secondo i filtri indicati.</summary>
    Task<IReadOnlyList<Verdict>> QueryAsync(VerdictQuery query, CancellationToken ct = default);

    /// <summary>Persiste una diagnosi collegata a un verdetto.</summary>
    Task SaveDiagnosisAsync(string tenantId, Diagnosis diagnosis, CancellationToken ct = default);

    /// <summary>
    /// Recupera la diagnosi più recente collegata a un verdetto. Restituisce null se non ne esiste
    /// nessuna (o non appartiene al tenant).
    /// </summary>
    Task<Diagnosis?> GetDiagnosisByVerdictIdAsync(string tenantId, string verdictId, CancellationToken ct = default);

    /// <summary>
    /// Registra il feedback umano su un verdetto. Se <paramref name="criterionId"/> è specificato,
    /// il feedback si riferisce a quel singolo criterio; null = feedback sull'intero verdetto.
    /// </summary>
    Task RecordFeedbackAsync(
        string tenantId, string verdictId, VerdictFeedback feedback, string? criterionId = null, CancellationToken ct = default);

    /// <summary>
    /// Recupera lo storico di feedback più recente per un (judge, rubrica), fino a
    /// <paramref name="limit"/> voci, ordinato dal più recente. Alimenta la calibrazione della
    /// confidenza (§E13): ogni voce riporta anche l'eventuale <see cref="FeedbackRecord.CriterionId"/>.
    /// </summary>
    Task<IReadOnlyList<FeedbackRecord>> GetFeedbackHistoryAsync(
        string tenantId, string judgeId, string rubricId, int limit, CancellationToken ct = default);
}
