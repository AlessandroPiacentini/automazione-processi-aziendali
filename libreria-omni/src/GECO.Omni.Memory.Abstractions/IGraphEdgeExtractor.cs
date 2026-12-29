namespace GECO.Omni.Memory;

/// <summary>
/// Analyses a newly written <see cref="MemoryItem"/> and its semantic neighbours to
/// produce typed <see cref="MemoryEdge"/> entries that should be persisted in the graph.
/// Implementations may use an LLM, heuristic rules, or any other strategy.
/// </summary>
/// <remarks>
/// Registered as an optional singleton. When absent, <c>GraphEdgeExtractionStep</c>
/// in the write pipeline is silently skipped.
/// </remarks>
public interface IGraphEdgeExtractor
{
    /// <summary>
    /// Returns the edges to persist between <paramref name="newItem"/> and each neighbour.
    /// An empty collection means no relationship was identified and no edges will be written.
    /// </summary>
    /// <param name="newItem">The item just written to the store.</param>
    /// <param name="neighbours">Semantically close items found in the same tenant scope.</param>
    /// <param name="ct">Cancellation token. Implementations should honour short deadlines (≤ 3 s).</param>
    Task<IReadOnlyList<MemoryEdge>> ExtractEdgesAsync(
        MemoryItem newItem,
        IReadOnlyList<MemoryItem> neighbours,
        CancellationToken ct = default);
}
