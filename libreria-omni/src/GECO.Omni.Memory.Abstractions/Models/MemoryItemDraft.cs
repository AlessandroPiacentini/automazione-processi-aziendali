using System.Text.Json;

namespace GECO.Omni.Memory;

/// <summary>
/// Input record for the write pipeline. The framework populates the fields it manages:
/// <see cref="MemoryItem.Id"/>, initial <see cref="MemoryItem.Importance"/>,
/// <see cref="MemoryItem.CreatedAt"/>, <see cref="MemoryItem.AccessCount"/>,
/// and <see cref="MemoryItem.Embedding"/> metadata.
/// </summary>
/// <param name="Scope">Target visibility scope.</param>
/// <param name="Category">Hierarchical category.</param>
/// <param name="Content">Content to embed and store.</param>
/// <param name="Tags">Optional free-form tags.</param>
/// <param name="Metadata">Optional arbitrary JSON metadata.</param>
/// <param name="Confidence">Confidence in the fact's accuracy; defaults to <c>0.7</c>.</param>
/// <param name="SourceRunId">TraceId of the agent run producing this draft.</param>
/// <param name="SupersedesId">Direct supersedence: id of the item being invalidated, if known.</param>
/// <param name="SupersedesQuery">Semantic supersedence: natural language query to find the item being invalidated.</param>
/// <param name="ChunkingPolicy">
/// When non-null, the write pipeline splits the content into chunks before writing.
/// Each chunk becomes a separate <see cref="MemoryItem"/>; the pipeline returns
/// <see cref="WriteOutcome.Chunked"/> after all chunks are stored.
/// </param>
public sealed record MemoryItemDraft(
    MemoryScope Scope,
    MemoryCategory Category,
    MemoryContent Content,
    IReadOnlyList<string>? Tags = null,
    IReadOnlyDictionary<string, JsonElement>? Metadata = null,
    double Confidence = 0.7,
    string? SourceRunId = null,
    string? SupersedesId = null,
    string? SupersedesQuery = null,
    ChunkingOptions? ChunkingPolicy = null);
