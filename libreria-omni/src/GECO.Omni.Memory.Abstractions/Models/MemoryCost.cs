namespace GECO.Omni.Memory;

/// <summary>
/// A cost event recorded by <see cref="IMemoryQuotaPolicy"/> for governance tracking.
/// </summary>
/// <param name="TenantId">Tenant that incurred the cost.</param>
/// <param name="OperationType">
/// Type of operation: <c>"embed.text"</c>, <c>"distill"</c>, <c>"search"</c>, or <c>"storage.write"</c>.
/// </param>
/// <param name="Quantity">Unit quantity consumed (tokens, bytes, or count depending on <paramref name="OperationType"/>).</param>
/// <param name="EstimatedUsd">Approximate cost in USD, when available.</param>
/// <param name="ProviderId">Provider that performed the operation, if applicable.</param>
/// <param name="Timestamp">UTC time of the cost event.</param>
public sealed record MemoryCost(
    string TenantId,
    string OperationType,
    double Quantity,
    decimal? EstimatedUsd,
    string? ProviderId,
    DateTime Timestamp);
