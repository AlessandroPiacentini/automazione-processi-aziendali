namespace GECO.Omni.Memory;

/// <summary>
/// Aggregated health status of the memory subsystem.
/// </summary>
/// <param name="IsHealthy">Overall health flag.</param>
/// <param name="Status">Human-readable status string: <c>"Healthy"</c>, <c>"Degraded"</c>, or <c>"Unhealthy"</c>.</param>
/// <param name="Details">Per-component diagnostic details keyed by component name.</param>
/// <param name="CheckedAt">UTC time when the health check was performed.</param>
public sealed record MemoryHealthStatus(
    bool IsHealthy,
    string Status,
    IReadOnlyDictionary<string, string> Details,
    DateTime CheckedAt);
