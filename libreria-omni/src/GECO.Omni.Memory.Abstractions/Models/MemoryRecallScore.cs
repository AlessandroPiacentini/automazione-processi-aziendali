namespace GECO.Omni.Memory;

/// <summary>
/// Decomposed recall score for a single <see cref="MemoryItem"/>.
/// </summary>
/// <param name="TotalScore">Weighted composite score used for ranking.</param>
/// <param name="Similarity">Raw cosine similarity to the query vector.</param>
/// <param name="ImportanceContribution">Contribution of the item's importance weight.</param>
/// <param name="RecencyContribution">Contribution of the recency decay factor.</param>
/// <param name="ScopeBonusContribution">Contribution of the scope specificity bonus.</param>
public sealed record MemoryRecallScore(
    double TotalScore,
    double Similarity,
    double ImportanceContribution,
    double RecencyContribution,
    double ScopeBonusContribution);
