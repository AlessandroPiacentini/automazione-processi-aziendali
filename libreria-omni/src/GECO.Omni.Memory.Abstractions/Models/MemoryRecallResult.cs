namespace GECO.Omni.Memory;

/// <summary>
/// A single result entry returned by <see cref="IMemoryService.RecallAsync"/>.
/// </summary>
/// <param name="Item">The recalled memory item.</param>
/// <param name="Score">Decomposed scoring information for the item.</param>
public sealed record MemoryRecallResult(
    MemoryItem Item,
    MemoryRecallScore Score);
