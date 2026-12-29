namespace GECO.Omni.Memory;

/// <summary>
/// Result of a <see cref="IMemoryService.RememberAsync"/> call.
/// Carries both the persisted item and the outcome kind so callers can distinguish
/// between a fresh insert, a deduplication merge, and a supersedence write.
/// </summary>
/// <param name="Item">
/// The resulting <see cref="MemoryItem"/>.
/// When <see cref="Outcome"/> is <see cref="WriteOutcome.Merged"/>, this is the
/// existing item that was updated, not a newly inserted one.
/// </param>
/// <param name="Outcome">What the write pipeline did.</param>
/// <param name="SupersededItemId">
/// Id of the item that was superseded, when <see cref="Outcome"/> is
/// <see cref="WriteOutcome.Superseded"/>; <see langword="null"/> otherwise.
/// </param>
/// <param name="DetectedContradictions">
/// Contradictions found during writing when <see cref="ContradictionPolicy.ReportAndProceed"/>
/// is active; <see langword="null"/> when the policy is <see cref="ContradictionPolicy.Ignore"/>
/// or no contradictions were found.
/// </param>
public sealed record MemoryWriteResult(
    MemoryItem Item,
    WriteOutcome Outcome,
    string? SupersededItemId = null,
    IReadOnlyList<ContradictionPair>? DetectedContradictions = null);
