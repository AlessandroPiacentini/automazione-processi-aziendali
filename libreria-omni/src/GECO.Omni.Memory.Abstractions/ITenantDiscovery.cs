namespace GECO.Omni.Memory;

/// <summary>
/// Enumerates tenants known to the memory subsystem.
/// Used by background maintenance workers and storage migration tooling.
/// </summary>
public interface ITenantDiscovery
{
    /// <summary>Returns the ids of all tenants discovered. Order is unspecified.</summary>
    IReadOnlyList<string> ListTenants();
}
