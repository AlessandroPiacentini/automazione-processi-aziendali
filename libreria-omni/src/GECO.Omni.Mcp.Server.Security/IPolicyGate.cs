using GECO.Omni.Mcp.Abstractions;

namespace GECO.Omni.Mcp.Server.Security;

/// <summary>
/// Authorizes (or denies) a tool invocation BEFORE it runs. Receives the tool
/// metadata + the session principal; throws <see cref="PolicyDeniedException"/>
/// when denied.
/// </summary>
public interface IPolicyGate
{
    ValueTask AuthorizeAsync(IMcpServerTool tool, IMcpServerSession session, CancellationToken ct);
}

/// <summary>Thrown by an <see cref="IPolicyGate"/> when a tool call must be rejected.</summary>
public sealed class PolicyDeniedException : Exception
{
    public string ToolName { get; }
    public string Reason   { get; }

    public PolicyDeniedException(string toolName, string reason)
        : base($"Policy denied tool '{toolName}': {reason}")
    {
        ToolName = toolName;
        Reason   = reason;
    }
}
