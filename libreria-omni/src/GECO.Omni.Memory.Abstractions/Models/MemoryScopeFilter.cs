namespace GECO.Omni.Memory;

/// <summary>
/// Filter that constrains which scopes are considered during a recall query.
/// <see cref="TenantId"/> is always required to enforce multi-tenant isolation.
/// </summary>
/// <param name="TenantId">Mandatory tenant identifier.</param>
/// <param name="ProjectId">When set, restricts project-scope results to this project.</param>
/// <param name="UserId">When set, restricts user-scope results to this user.</param>
/// <param name="IncludeTenantScope">Whether tenant-scoped items are included.</param>
/// <param name="IncludeProjectScopes">Whether project-scoped items are included.</param>
/// <param name="IncludeUserScopes">Whether user-scoped items are included.</param>
/// <param name="CompositeMatch">Dimension key-value pairs that must all match for composite-scoped items.</param>
public sealed record MemoryScopeFilter(
    string TenantId,
    string? ProjectId = null,
    string? UserId = null,
    bool IncludeTenantScope = true,
    bool IncludeProjectScopes = true,
    bool IncludeUserScopes = true,
    IReadOnlyDictionary<string, string>? CompositeMatch = null);
