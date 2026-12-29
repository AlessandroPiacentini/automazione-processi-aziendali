namespace GECO.Omni.Memory;

/// <summary>
/// Immutable audit event recorded by <see cref="IMemoryAuditLog"/>.
/// Payloads are never stored — only a hash is persisted.
/// </summary>
/// <param name="Timestamp">UTC time of the operation.</param>
/// <param name="TenantId">Tenant that owns the item.</param>
/// <param name="UserId">Optional user who triggered the operation.</param>
/// <param name="RunId">Optional agent run that triggered the operation.</param>
/// <param name="Operation">Operation kind: <c>"write"</c>, <c>"read"</c>, <c>"delete"</c>, or <c>"supersede"</c>.</param>
/// <param name="ItemId">Id of the item affected.</param>
/// <param name="PayloadHash">SHA-256 hex hash of the content (no raw payload stored).</param>
/// <param name="ProviderId">Embedding provider used, if applicable.</param>
public sealed record MemoryAuditEntry(
    DateTime Timestamp,
    string TenantId,
    string? UserId,
    string? RunId,
    string Operation,
    string ItemId,
    string? PayloadHash,
    string? ProviderId);
