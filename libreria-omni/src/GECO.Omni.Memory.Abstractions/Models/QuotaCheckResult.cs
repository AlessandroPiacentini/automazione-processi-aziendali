namespace GECO.Omni.Memory;

/// <summary>
/// Result of a quota check performed by <see cref="IMemoryQuotaPolicy"/>.
/// In V1 the policy is always soft — <see cref="Allowed"/> is always <see langword="true"/>
/// but <see cref="WarningMessage"/> is populated when a threshold is exceeded.
/// </summary>
/// <param name="Allowed">Whether the operation may proceed.</param>
/// <param name="WarningMessage">Soft-quota warning, or <see langword="null"/> when within limits.</param>
/// <param name="CurrentUsage">Current usage for the checked dimension.</param>
/// <param name="Limit">Configured warning threshold for the checked dimension.</param>
public sealed record QuotaCheckResult(
    bool Allowed,
    string? WarningMessage,
    double CurrentUsage,
    double Limit);
