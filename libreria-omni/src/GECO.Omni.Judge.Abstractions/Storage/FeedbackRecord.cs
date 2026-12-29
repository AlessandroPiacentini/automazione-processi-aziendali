namespace GECO.Omni.Judge;

/// <summary>Una voce di feedback registrata su un verdetto, come restituita da <see cref="IVerdictStore.GetFeedbackHistoryAsync"/>.</summary>
/// <param name="VerdictId">Verdetto a cui il feedback si riferisce.</param>
/// <param name="Feedback">Il feedback espresso.</param>
/// <param name="RecordedAt">Istante di registrazione del feedback.</param>
/// <param name="CriterionId">Criterio a cui il feedback si riferisce, se specifico; null se relativo all'intero verdetto.</param>
public sealed record FeedbackRecord(
    string VerdictId, VerdictFeedback Feedback, DateTimeOffset RecordedAt, string? CriterionId = null);
