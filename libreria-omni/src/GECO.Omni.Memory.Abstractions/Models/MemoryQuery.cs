using System.Text.Json;

namespace GECO.Omni.Memory;

/// <summary>
/// Parameters for a semantic recall operation.
/// </summary>
/// <param name="QueryContent">The content to embed and use as the search vector (text in V1).</param>
/// <param name="ScopeFilter">Mandatory scope constraints; must contain a non-empty <see cref="MemoryScopeFilter.TenantId"/>.</param>
/// <param name="CategoryFilter">Optional category constraints.</param>
/// <param name="MetadataFilter">Optional metadata key-value constraints applied server-side.</param>
/// <param name="TagsFilter">
/// Optional list of tags. When provided, only chunks that carry ALL the listed tags are returned.
/// Implemented as a server-side Qdrant keyword filter on the <c>tags</c> array payload field.
/// </param>
/// <param name="TopK">Maximum number of results to return.</param>
/// <param name="MinScore">Minimum composite score threshold; results below this are discarded.</param>
/// <param name="MinConfidence">Minimum confidence threshold; results below this are discarded.</param>
/// <param name="IncludeSuperseded">When <see langword="true"/>, superseded items are also returned.</param>
/// <param name="ScoringConfig">Optional scoring weight overrides; defaults are used when <see langword="null"/>.</param>
/// <param name="UseHyde">
/// When <see langword="true"/>, expand the query via HyDE before embedding.
/// Requires <see cref="IHydeGenerator"/> to be registered; silently skipped otherwise.
/// </param>
/// <param name="UseReranking">
/// When <see langword="true"/>, pass candidates through the cross-encoder reranker.
/// Requires <see cref="ICrossEncoderReranker"/> to be registered; silently skipped otherwise.
/// </param>
/// <param name="HydeSystemPrompt">Optional override for the HyDE generation system prompt.</param>
/// <param name="UseGraphExpansion">
/// When <see langword="true"/>, expand the result set with graph neighbours (1 hop).
/// Requires <see cref="IMemoryGraph"/> to be registered; silently skipped otherwise.
/// </param>
public sealed record MemoryQuery(
    MemoryContent QueryContent,
    MemoryScopeFilter ScopeFilter,
    MemoryCategoryFilter? CategoryFilter = null,
    IReadOnlyDictionary<string, JsonElement>? MetadataFilter = null,
    IReadOnlyList<string>? TagsFilter = null,
    int TopK = 10,
    double MinScore = 0.3,
    double MinConfidence = 0.0,
    bool IncludeSuperseded = false,
    RecallScoringConfig? ScoringConfig = null,
    bool UseHyde = false,
    bool UseReranking = false,
    string? HydeSystemPrompt = null,
    bool UseGraphExpansion = false);
