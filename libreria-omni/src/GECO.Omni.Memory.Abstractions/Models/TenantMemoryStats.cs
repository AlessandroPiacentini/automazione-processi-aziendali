namespace GECO.Omni.Memory;

/// <summary>
/// Aggregated statistics for a single tenant's memory store.
/// </summary>
/// <param name="TenantId">The tenant these statistics belong to.</param>
/// <param name="TotalItems">Total item count including superseded items.</param>
/// <param name="ActiveItems">Items not yet superseded.</param>
/// <param name="SupersededItems">Items that have been superseded.</param>
/// <param name="AverageImportance">Mean importance across all active items.</param>
/// <param name="OldestItemAt">Creation time of the oldest active item, or <see langword="null"/> if the store is empty.</param>
/// <param name="NewestItemAt">Creation time of the newest active item, or <see langword="null"/> if the store is empty.</param>
/// <param name="ItemsByCategory">Item counts broken down by category string.</param>
/// <param name="EstimatedStorageBytes">Approximate disk usage for this tenant's database file.</param>
public sealed record TenantMemoryStats(
    string TenantId,
    int TotalItems,
    int ActiveItems,
    int SupersededItems,
    double AverageImportance,
    DateTime? OldestItemAt,
    DateTime? NewestItemAt,
    IReadOnlyDictionary<string, int> ItemsByCategory,
    long EstimatedStorageBytes);
