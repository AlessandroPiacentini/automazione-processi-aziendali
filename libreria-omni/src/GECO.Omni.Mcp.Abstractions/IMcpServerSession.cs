namespace GECO.Omni.Mcp.Abstractions;

/// <summary>
/// Per-client server-side session state. One session per connected MCP client.
/// Carries the resolved principal (for auth), client info, and capability negotiation result.
/// </summary>
public interface IMcpServerSession
{
    /// <summary>Stable id assigned at session creation.</summary>
    string SessionId { get; }

    /// <summary>Resolved principal for the connecting client. <c>null</c> when transport requires no auth.</summary>
    IMcpPrincipal? Principal { get; }

    /// <summary>Client-reported info from <c>initialize</c> handshake.</summary>
    McpClientInfo? ClientInfo { get; }

    /// <summary>Protocol version negotiated with the client (e.g. <c>2025-06-18</c>).</summary>
    string ProtocolVersion { get; }

    /// <summary>Per-session bag for arbitrary state attached by middleware.</summary>
    IDictionary<string, object?> Items { get; }
}

public sealed record McpClientInfo(string Name, string Version);

/// <summary>
/// Resolved identity for the connecting MCP client. Populated by <c>IPrincipalResolver</c>
/// from credentials passed by the transport (Bearer token, mTLS cert, etc).
/// </summary>
public interface IMcpPrincipal
{
    string Id { get; }
    string? DisplayName { get; }
    IReadOnlyCollection<string> Roles { get; }
    IReadOnlyDictionary<string, string> Claims { get; }
}
