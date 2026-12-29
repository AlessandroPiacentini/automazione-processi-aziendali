namespace GECO.Omni.Memory;

/// <summary>
/// A directed, typed relationship between two <see cref="MemoryItem"/> nodes in the memory graph.
/// </summary>
/// <param name="TenantId">Multi-tenant isolation key. Must match both items' tenant.</param>
/// <param name="FromId">Source memory item id.</param>
/// <param name="ToId">Target memory item id.</param>
/// <param name="Type">Semantic relationship type.</param>
/// <param name="Weight">Relationship strength in [0, 1]. Default <c>1.0</c>.</param>
/// <param name="CreatedAt">UTC timestamp when the edge was created.</param>
/// <param name="SourceRunId">Agent run id that produced this edge, or <see langword="null"/>.</param>
public sealed record MemoryEdge(
    string TenantId,
    string FromId,
    string ToId,
    EdgeType Type,
    float Weight,
    DateTime CreatedAt,
    string? SourceRunId = null);
