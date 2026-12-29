namespace GECO.Omni.Judge;

/// <summary>
/// Esito completo di un'investigazione di <see cref="IDiagnosisEngine"/>: la diagnosi prodotta e le
/// evidenze raccolte durante l'investigazione stessa (es. output dei probe invocati dall'agente
/// investigativo), da persistere nel <c>CaseFile</c> se l'investigazione è collegata a un caso
/// (<see cref="JudgmentContext.CaseId"/>).
/// </summary>
/// <param name="Diagnosis">La diagnosi prodotta.</param>
/// <param name="InvestigationEvidence">
/// Evidenze raccolte durante l'investigazione, citate da <see cref="RootCauseHypothesis.Citations"/>
/// insieme alle evidenze originali del verdetto. Vuota se l'investigazione non ha raccolto nulla di nuovo.
/// </param>
public sealed record DiagnosisResult(
    Diagnosis Diagnosis,
    IReadOnlyList<Evidence> InvestigationEvidence);
