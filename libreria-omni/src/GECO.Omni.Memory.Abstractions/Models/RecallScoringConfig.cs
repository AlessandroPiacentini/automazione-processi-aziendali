namespace GECO.Omni.Memory;

/// <summary>
/// Weights used by <see cref="IRecallScorer"/> to compute the composite recall score.
/// All weights should sum to 1.0 for a normalised score, but the scorer does not enforce this.
/// </summary>
/// <param name="SimilarityWeight">Weight applied to the raw vector similarity.</param>
/// <param name="ImportanceWeight">Weight applied to the item's importance score.</param>
/// <param name="RecencyWeight">Weight applied to the recency decay factor.</param>
/// <param name="ScopeBonusWeight">Weight applied to the scope specificity bonus.</param>
/// <param name="RecencyDecayDays">Half-life of the recency decay curve in days.</param>
public sealed record RecallScoringConfig(
    double SimilarityWeight = 0.6,
    double ImportanceWeight = 0.2,
    double RecencyWeight = 0.1,
    double ScopeBonusWeight = 0.1,
    double RecencyDecayDays = 30.0);
