using System.Text.Json;
using GECO.Omni.Mcp.Abstractions;

namespace GECO.Omni.Mcp.Core.Server;

/// <summary>
/// Routes <c>tools/list</c> and <c>tools/call</c> JSON-RPC requests to the
/// registered <see cref="IMcpServerTool"/> instances.
/// </summary>
public sealed class ToolDispatcher
{
    private readonly IReadOnlyDictionary<string, IMcpServerTool> _tools;

    public ToolDispatcher(IEnumerable<IMcpServerTool> tools)
    {
        _tools = tools.ToDictionary(t => t.Name, StringComparer.Ordinal);
    }

    public int Count => _tools.Count;

    /// <summary>Build the response payload for an MCP <c>tools/list</c> request.</summary>
    public JsonElement BuildListResponse()
    {
        var descriptors = _tools.Values
            .Select(t => new McpToolDescriptor(
                Name:         t.Name,
                Title:        t.Title,
                Description:  t.Description,
                InputSchema:  t.InputSchema,
                OutputSchema: t.OutputSchema,
                Annotations:  t.Annotations.Count == 0 ? null : t.Annotations))
            .ToArray();

        return JsonRpcCodec.ToElement(new { tools = descriptors });
    }

    /// <summary>Execute a <c>tools/call</c> request against the matching tool.</summary>
    public async ValueTask<JsonElement> CallAsync(
        JsonElement @params, IMcpServerSession session, CancellationToken ct)
    {
        if (@params.ValueKind != JsonValueKind.Object)
            throw McpException.InvalidParams("tools/call expects an object payload");
        if (!@params.TryGetProperty("name", out var nameProp) || nameProp.ValueKind != JsonValueKind.String)
            throw McpException.InvalidParams("tools/call: missing 'name'");

        var name = nameProp.GetString()!;
        if (!_tools.TryGetValue(name, out var tool))
            throw McpException.ToolNotFound(name);

        var args = @params.TryGetProperty("arguments", out var argsProp)
            ? argsProp
            : JsonRpcCodec.ToElement(new { });

        var request = new McpToolCallRequest(name, args, session);
        var result  = await tool.InvokeAsync(request, ct);
        return JsonRpcCodec.ToElement(result);
    }
}
