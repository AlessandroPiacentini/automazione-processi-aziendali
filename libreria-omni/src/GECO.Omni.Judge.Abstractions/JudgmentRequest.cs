namespace GECO.Omni.Judge;

/// <summary>Richiesta di giudizio one-shot rivolta a <see cref="IJudgeService.JudgeAsync"/>.</summary>
/// <param name="TenantId">Tenant richiedente.</param>
/// <param name="Subject">Cosa deve essere giudicato.</param>
/// <param name="RubricId">Identificativo della rubrica da applicare.</param>
/// <param name="RubricVersion">Versione della rubrica; se null viene usata la più recente.</param>
/// <param name="EvidenceOverride">Richiesta di evidenze da usare al posto di <see cref="Rubric.DefaultEvidence"/>.</param>
/// <param name="InlineEvidence">Evidenze già in possesso del chiamante, aggiunte a quelle raccolte dai collector.</param>
/// <param name="RequestDiagnosis">Se true, forza la diagnosi anche quando il verdetto è Pass.</param>
/// <param name="Metadata">Metadati liberi opzionali, propagati nel <see cref="JudgmentContext"/>.</param>
/// <param name="CaseId">
/// Se il giudizio proviene da un caso persistente aperto (<see cref="IJudgeService.AdjudicateCaseAsync"/>),
/// l'identificativo del caso — propagato sul <see cref="Verdict.CaseId"/> del verdetto prodotto,
/// così <c>ICaseFileStore</c> può derivare <see cref="CaseFile.VerdictIds"/> interrogando lo storage.
/// Null per giudizi one-shot non collegati a un caso.
/// </param>
public sealed record JudgmentRequest(
    string TenantId,
    JudgmentSubject Subject,
    string RubricId,
    string? RubricVersion = null,
    EvidenceRequest? EvidenceOverride = null,
    IReadOnlyList<Evidence>? InlineEvidence = null,
    bool RequestDiagnosis = false,
    IReadOnlyDictionary<string, string>? Metadata = null,
    string? CaseId = null);
