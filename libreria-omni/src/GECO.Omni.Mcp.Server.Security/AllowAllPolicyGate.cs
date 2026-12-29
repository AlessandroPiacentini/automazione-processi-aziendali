using GECO.Omni.Mcp.Abstractions;

namespace GECO.Omni.Mcp.Server.Security;

/// <summary>Default permissive gate — every call is authorized. Useful for dev / stdio.</summary>
public sealed class AllowAllPolicyGate : IPolicyGate
{
    public ValueTask AuthorizeAsync(IMcpServerTool tool, IMcpServerSession session, CancellationToken ct) =>
        ValueTask.CompletedTask;
}
