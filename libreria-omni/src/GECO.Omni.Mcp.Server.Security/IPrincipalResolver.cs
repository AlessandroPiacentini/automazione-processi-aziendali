using GECO.Omni.Mcp.Abstractions;

namespace GECO.Omni.Mcp.Server.Security;

/// <summary>
/// Resolves an <see cref="IMcpPrincipal"/> from transport-level credentials
/// (Bearer token, mTLS cert subject, custom HTTP header). Stdio transport
/// typically uses an <see cref="AnonymousPrincipalResolver"/> — the spawning
/// process already owns the privilege boundary.
/// </summary>
public interface IPrincipalResolver
{
    ValueTask<IMcpPrincipal?> ResolveAsync(IReadOnlyDictionary<string, string> credentials, CancellationToken ct);
}

public sealed class AnonymousPrincipalResolver : IPrincipalResolver
{
    public ValueTask<IMcpPrincipal?> ResolveAsync(
        IReadOnlyDictionary<string, string> credentials, CancellationToken ct) =>
        ValueTask.FromResult<IMcpPrincipal?>(null);
}

public sealed class StaticPrincipal : IMcpPrincipal
{
    public string Id { get; }
    public string? DisplayName { get; }
    public IReadOnlyCollection<string> Roles { get; }
    public IReadOnlyDictionary<string, string> Claims { get; }

    public StaticPrincipal(
        string id,
        string? displayName = null,
        IReadOnlyCollection<string>? roles = null,
        IReadOnlyDictionary<string, string>? claims = null)
    {
        Id          = id;
        DisplayName = displayName;
        Roles       = roles  ?? [];
        Claims      = claims ?? new Dictionary<string, string>();
    }
}
