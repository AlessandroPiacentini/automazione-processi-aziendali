namespace GECO.Omni.Memory;

/// <summary>
/// A pair of memory items detected as contradicting each other during a write operation.
/// </summary>
/// <param name="ExistingItem">The item already stored in memory.</param>
/// <param name="Score">
/// Contradiction confidence in [0, 1]. Higher values indicate a stronger contradiction.
/// Values above the configured threshold (default 0.65) trigger the active policy.
/// </param>
public sealed record ContradictionPair(MemoryItem ExistingItem, float Score);
