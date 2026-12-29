namespace GECO.Omni.Memory;

/// <summary>
/// Visibility scope of a <see cref="MemoryItem"/>. <see cref="TenantId"/> is mandatory (multi-tenancy).
/// Subclasses specialise the dimension: project, user, or composite.
/// </summary>
public abstract record MemoryScope(string TenantId)
{
    /// <summary>Discriminator string stored in the backend.</summary>
    public abstract string ScopeType { get; }

    /// <summary>Scope visible to the entire tenant.</summary>
    /// <param name="TenantId">The tenant identifier.</param>
    public sealed record Tenant(string TenantId) : MemoryScope(TenantId)
    {
        /// <inheritdoc/>
        public override string ScopeType => "tenant";
    }

    /// <summary>Scope restricted to a specific project within the tenant.</summary>
    /// <param name="TenantId">The tenant identifier.</param>
    /// <param name="ProjectId">The project identifier.</param>
    public sealed record Project(string TenantId, string ProjectId) : MemoryScope(TenantId)
    {
        /// <inheritdoc/>
        public override string ScopeType => "project";
    }

    /// <summary>Scope restricted to a specific user within the tenant.</summary>
    /// <param name="TenantId">The tenant identifier.</param>
    /// <param name="UserId">The user identifier.</param>
    public sealed record User(string TenantId, string UserId) : MemoryScope(TenantId)
    {
        /// <inheritdoc/>
        public override string ScopeType => "user";
    }

    /// <summary>
    /// Extension scope with custom dimensions. Use when standard scopes are insufficient
    /// (e.g., computer-vision consumers may need device_id, camera_id dimensions).
    /// </summary>
    /// <param name="TenantId">The tenant identifier.</param>
    /// <param name="Dimensions">Custom key-value dimensions that define this scope.</param>
    public sealed record Composite(
        string TenantId,
        IReadOnlyDictionary<string, string> Dimensions) : MemoryScope(TenantId)
    {
        /// <inheritdoc/>
        public override string ScopeType => "composite";
    }
}
