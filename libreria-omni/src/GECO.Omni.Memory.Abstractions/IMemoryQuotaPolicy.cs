namespace GECO.Omni.Memory;

/// <summary>
/// Governance policy that tracks memory operation costs and enforces quota limits.
/// V1 implements a soft policy (warning + <c>Allowed=true</c>).
/// V2 will add hard-block enforcement.
/// </summary>
public interface IMemoryQuotaPolicy
{
    /// <summary>
    /// Checks whether a proposed write or embed operation is within quota.
    /// In V1, always returns <c>Allowed=true</c> with an optional warning.
    /// </summary>
    /// <param name="tenantId">Tenant to check.</param>
    /// <param name="operation">Operation type, e.g. <c>"embed.text"</c>, <c>"distill"</c>.</param>
    /// <param name="quantity">Quantity consumed (tokens, bytes, or count).</param>
    /// <param name="ct">Cancellation token.</param>
    Task<QuotaCheckResult> CheckWriteAsync(
        string tenantId, string operation, double quantity, CancellationToken ct = default);

    /// <summary>
    /// Records a cost event for tracking and future quota evaluation.
    /// </summary>
    Task RecordCostAsync(MemoryCost cost, CancellationToken ct = default);
}
