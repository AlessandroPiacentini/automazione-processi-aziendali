namespace GECO.Omni.Memory;

/// <summary>
/// Persists and queries relational edges between <see cref="MemoryItem"/> nodes.
/// Implementations are tenant-scoped: all operations require a <c>tenantId</c>.
/// </summary>
public interface IMemoryGraph
{
    /// <summary>Persists a new directed edge (upsert semantics on duplicate from/to/type).</summary>
    Task AddEdgeAsync(MemoryEdge edge, CancellationToken ct = default);

    /// <summary>
    /// Returns all edges connected to <paramref name="itemId"/> in the specified direction.
    /// </summary>
    Task<IReadOnlyList<MemoryEdge>> GetEdgesAsync(
        string tenantId,
        string itemId,
        EdgeDirection direction = EdgeDirection.Outgoing,
        CancellationToken ct = default);

    /// <summary>
    /// Expands a seed set of item ids by traversing the graph up to <paramref name="maxHops"/>
    /// hops and loading the corresponding <see cref="MemoryItem"/> records.
    /// Items not found in the store are silently skipped.
    /// </summary>
    Task<IReadOnlyList<MemoryItem>> ExpandAsync(
        string tenantId,
        IReadOnlyList<string> seedIds,
        int maxHops = 1,
        CancellationToken ct = default);

    /// <summary>
    /// Removes all edges where <paramref name="itemId"/> is either source or target.
    /// Called automatically when an item is deleted.
    /// </summary>
    Task DeleteEdgesForItemAsync(string tenantId, string itemId, CancellationToken ct = default);
}
