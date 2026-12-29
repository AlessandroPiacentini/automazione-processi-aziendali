namespace GECO.Omni.Judge;

/// <summary>
/// Esito del giudizio su un singolo <see cref="RubricCriterion"/>. Le citazioni sono
/// obbligatorie quando <see cref="Outcome"/> è diverso da <see cref="VerdictOutcome.Pass"/>
/// (invariante applicata da <c>VerdictValidationStep</c> in Judge.Core, non da questo tipo).
/// </summary>
/// <param name="CriterionId">Identificativo del criterio giudicato.</param>
/// <param name="Outcome">Esito del criterio.</param>
/// <param name="Score">Punteggio normalizzato in [0,1] rispetto alla <see cref="RubricCriterion.Scale"/> (vedi <see cref="ScaleNormalizer"/>).</param>
/// <param name="Confidence">Confidenza del judge in [0,1] su questo specifico finding.</param>
/// <param name="Severity">Severità del finding.</param>
/// <param name="Rationale">Motivazione testuale specifica del criterio.</param>
/// <param name="Citations">Evidenze che motivano il finding.</param>
public sealed record CriterionFinding(
    string CriterionId,
    VerdictOutcome Outcome,
    double Score,
    double Confidence,
    EvidenceSeverity Severity,
    string Rationale,
    IReadOnlyList<EvidenceRef> Citations);
