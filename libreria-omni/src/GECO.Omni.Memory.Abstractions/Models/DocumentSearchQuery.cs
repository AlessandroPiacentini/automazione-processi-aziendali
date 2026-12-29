namespace GECO.Omni.Memory;

/// <summary>Query parameters for document search.</summary>
/// <param name="Scope">The memory scope to search in (tenant or user).</param>
/// <param name="Query">The text query to embed and use as the search vector.</param>
/// <param name="TopK">Maximum number of results to return.</param>
/// <param name="Category">Optional category filter applied server-side.</param>
/// <param name="Tags">
/// Optional list of tags. When provided, only chunks that carry ALL the listed tags
/// are returned (server-side Qdrant keyword filter on the <c>tags</c> array field).
/// Pass a single topic-slug to restrict the freshness check to content specifically
/// indexed for that topic.
/// </param>
public sealed record DocumentSearchQuery(
    MemoryScope Scope,
    string Query,
    int TopK = 5,
    string? Category = null,
    IReadOnlyList<string>? Tags = null);
