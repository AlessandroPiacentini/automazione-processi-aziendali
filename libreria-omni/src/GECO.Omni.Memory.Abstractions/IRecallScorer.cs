namespace GECO.Omni.Memory;

/// <summary>
/// Strategy that computes the composite recall score for a candidate item.
/// The default implementation applies weighted similarity, importance, recency decay,
/// and scope specificity. Consumers may replace this with a custom strategy.
/// </summary>
public interface IRecallScorer
{
    /// <summary>
    /// Scores a single candidate item against the originating query.
    /// </summary>
    /// <param name="item">The candidate memory item.</param>
    /// <param name="rawSimilarity">Cosine similarity between the item embedding and the query embedding (0..1).</param>
    /// <param name="query">The originating recall query, containing scoring config.</param>
    /// <param name="now">Reference UTC timestamp for recency decay calculation.</param>
    /// <returns>Decomposed score with the composite total.</returns>
    MemoryRecallScore Score(MemoryItem item, double rawSimilarity, MemoryQuery query, DateTime now);
}
