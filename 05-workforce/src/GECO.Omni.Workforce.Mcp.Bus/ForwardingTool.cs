using System.Text.Json;
using GECO.Omni.Mcp.Abstractions;
using GECO.Omni.Workforce.Domain;

namespace GECO.Omni.Workforce.Mcp.Bus;

/// <summary>
/// Un tool di <c>geco-bus</c>: espone al modello nome e schema di <see cref="BusToolDefinition"/> e inoltra la chiamata all'API del
/// bus. Non decide nulla e non conosce l'agente: identità, permessi e regole le applica il control plane dal token di turno (ADR-010).
/// </summary>
internal sealed class ForwardingTool : IMcpServerTool
{
    private readonly BusToolDefinition _definition;
    private readonly BusClient _client;

    public ForwardingTool(BusToolDefinition definition, BusClient client)
    {
        _definition = definition;
        _client = client;
    }

    public string Name => _definition.Name;

    public string? Title => _definition.Title;

    public string Description => _definition.Description;

    public JsonElement InputSchema => _definition.InputSchema;

    public JsonElement? OutputSchema => null;

    public IReadOnlyDictionary<string, object?> Annotations { get; } = new Dictionary<string, object?>
    {
        ["readOnlyHint"] = false,
        ["destructiveHint"] = false,
        ["openWorldHint"] = false,
    };

    public async ValueTask<McpToolCallResult> InvokeAsync(McpToolCallRequest request, CancellationToken ct)
    {
        var result = await _client.CallAsync(_definition.Name, request.Arguments, ct).ConfigureAwait(false);
        return result.Ok ? McpToolCallResult.Text(result.Text) : McpToolCallResult.Error(result.Text);
    }
}
