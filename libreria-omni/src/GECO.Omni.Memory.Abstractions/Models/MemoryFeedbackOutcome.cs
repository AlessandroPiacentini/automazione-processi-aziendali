namespace GECO.Omni.Memory;

/// <summary>
/// Outcome classification supplied by the caller when recording feedback on a recalled item.
/// Used by <see cref="IMemoryService.RecordFeedbackAsync"/> to adjust the item's confidence.
/// </summary>
public enum MemoryFeedbackOutcome
{
    /// <summary>The item was accurate and helped answer the query.</summary>
    Correct,

    /// <summary>The item contained incorrect or misleading information.</summary>
    Wrong,

    /// <summary>The item was retrieved but was not relevant to the query.</summary>
    Irrelevant,

    /// <summary>The item was once accurate but is no longer current.</summary>
    Outdated,
}
