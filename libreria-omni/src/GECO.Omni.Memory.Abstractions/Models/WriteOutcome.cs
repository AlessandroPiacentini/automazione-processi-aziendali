namespace GECO.Omni.Memory;

/// <summary>
/// Describes the outcome of a <see cref="IMemoryService.RememberAsync"/> call,
/// allowing callers to distinguish between a fresh insert, a deduplication merge,
/// and a supersedence write.
/// </summary>
public enum WriteOutcome
{
    /// <summary>A new memory item was created and persisted.</summary>
    Inserted,

    /// <summary>
    /// A near-duplicate of the draft was found.
    /// The existing item was updated in-place (access count, recency, tags merged).
    /// No new item was written.
    /// </summary>
    Merged,

    /// <summary>
    /// A new memory item was created and one or more previous items were marked as superseded.
    /// </summary>
    Superseded,

    /// <summary>
    /// The draft content exceeded the chunking threshold and was split into N independent items,
    /// each processed through the full write pipeline. No single top-level item was created.
    /// </summary>
    Chunked,
}
