using System.Text.Json;

namespace GECO.Omni.Memory;

/// <summary>
/// The primary immutable record stored in the memory backend.
/// Created by the write pipeline from a <see cref="MemoryItemDraft"/>.
/// </summary>
/// <param name="Id">Globally unique identifier (ULID or GUID).</param>
/// <param name="Scope">Visibility scope of this item.</param>
/// <param name="Category">Hierarchical category tag.</param>
/// <param name="Content">The stored content (text in V1).</param>
/// <param name="Tags">Free-form tags for filtering.</param>
/// <param name="Metadata">Arbitrary JSON metadata supplied by the consumer.</param>
/// <param name="Confidence">Consumer-supplied confidence score in [0, 1].</param>
/// <param name="Importance">Framework-managed importance score in [0, 1]. Decays over time.</param>
/// <param name="CreatedAt">UTC timestamp of creation.</param>
/// <param name="LastAccessedAt">UTC timestamp of last read access.</param>
/// <param name="AccessCount">Number of times this item has been recalled.</param>
/// <param name="SourceRunId">TraceId of the agent run that produced this item.</param>
/// <param name="SupersededBy">Id of the item that supersedes this one, if any.</param>
/// <param name="Embedding">Metadata about the vector embedding.</param>
public sealed record MemoryItem(
    string Id,
    MemoryScope Scope,
    MemoryCategory Category,
    MemoryContent Content,
    IReadOnlyList<string> Tags,
    IReadOnlyDictionary<string, JsonElement>? Metadata,
    double Confidence,
    double Importance,
    DateTime CreatedAt,
    DateTime LastAccessedAt,
    int AccessCount,
    string? SourceRunId,
    string? SupersededBy,
    EmbeddingMetadata Embedding);
