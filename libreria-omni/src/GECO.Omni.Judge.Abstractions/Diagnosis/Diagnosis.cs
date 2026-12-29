namespace GECO.Omni.Judge;

/// <summary>
/// Root cause analysis su un verdetto negativo. Prodotta da un <see cref="IDiagnosisEngine"/>;
/// le <see cref="SuggestedActions"/> sono sempre e solo proposte, mai eseguite automaticamente.
/// </summary>
/// <param name="DiagnosisId">Identificativo univoco della diagnosi.</param>
/// <param name="VerdictId">Verdetto a cui la diagnosi si riferisce.</param>
/// <param name="Hypotheses">Ipotesi di causa radice, ordinate per confidenza decrescente.</param>
/// <param name="Narrative">Spiegazione leggibile della diagnosi.</param>
/// <param name="SuggestedActions">Azioni correttive proposte, mai eseguite automaticamente.</param>
/// <param name="Diagnostician">Chi ha condotto la diagnosi.</param>
/// <param name="IssuedAt">Istante di emissione della diagnosi.</param>
public sealed record Diagnosis(
    string DiagnosisId,
    string VerdictId,
    IReadOnlyList<RootCauseHypothesis> Hypotheses,
    string Narrative,
    IReadOnlyList<string> SuggestedActions,
    JudgeIdentity Diagnostician,
    DateTimeOffset IssuedAt);
