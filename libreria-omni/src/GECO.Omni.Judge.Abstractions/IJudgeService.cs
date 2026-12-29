namespace GECO.Omni.Judge;

/// <summary>Facciata principale del subsistema Judge (equivalente di <c>IMemoryService</c> per Memory).</summary>
public interface IJudgeService
{
    /// <summary>Giudizio one-shot: raccoglie evidenze, giudica, applica policy, persiste.</summary>
    Task<JudgmentResult> JudgeAsync(JudgmentRequest request, CancellationToken ct = default);

    /// <summary>Apre un caso persistente (sessione di test, incidente in produzione).</summary>
    Task<string> OpenCaseAsync(string tenantId, JudgmentSubject subject, string rubricId, CancellationToken ct = default);

    /// <summary>Aggiunge evidenze a un caso aperto (streaming da test run o monitor).</summary>
    Task AppendEvidenceAsync(string tenantId, string caseId, IReadOnlyList<Evidence> evidence, CancellationToken ct = default);

    /// <summary>Emette (o ri-emette) il verdetto sul caso con le evidenze accumulate finora.</summary>
    Task<JudgmentResult> AdjudicateCaseAsync(string tenantId, string caseId, CancellationToken ct = default);

    /// <summary>
    /// Registra il feedback umano su un verdetto — alimenta la calibrazione. Se
    /// <paramref name="criterionId"/> è specificato, il feedback si riferisce a quel singolo
    /// criterio (usato per l'agreement rate per-criterio, §E13 AC3); null = feedback sull'intero verdetto.
    /// </summary>
    Task RecordFeedbackAsync(
        string tenantId, string verdictId, VerdictFeedback feedback, string? criterionId = null, CancellationToken ct = default);
}
