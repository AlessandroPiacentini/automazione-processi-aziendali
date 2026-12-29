namespace GECO.Omni.Judge;

/// <summary>
/// Criteri di giudizio, gerarchici e pesati. Le rubriche sono versionate: ogni <see cref="Verdict"/>
/// registra <see cref="Version"/>, così i confronti storici restano validi anche quando la rubrica evolve.
/// </summary>
/// <param name="RubricId">Identificativo kebab-case della rubrica, es. "prod-crash-triage".</param>
/// <param name="Version">Versione semver della rubrica, es. "1.2.0".</param>
/// <param name="Title">Titolo leggibile.</param>
/// <param name="Description">Descrizione estesa, opzionale.</param>
/// <param name="Criteria">Albero dei criteri di primo livello.</param>
/// <param name="DefaultEvidence">Evidenze richieste di default quando il chiamante non le sovrascrive.</param>
/// <param name="SystemGuidance">Istruzioni globali per il judge LLM, valide per l'intera rubrica.</param>
public sealed record Rubric(
    string RubricId,
    string Version,
    string Title,
    string? Description,
    IReadOnlyList<RubricCriterion> Criteria,
    EvidenceRequest? DefaultEvidence = null,
    string? SystemGuidance = null);
