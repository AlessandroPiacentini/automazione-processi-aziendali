using System.Text.Json;
using System.Text.Json.Serialization;

namespace GECO.Omni.Mcp.Abstractions;

/// <summary>
/// A tool exposed by an MCP server. Implementations describe themselves via
/// <see cref="InputSchema"/> (JSON Schema 2020-12) and are invoked through
/// <see cref="InvokeAsync"/>. The runtime ensures <see cref="Name"/> uniqueness.
/// </summary>
public interface IMcpServerTool
{
    /// <summary>snake_case unique tool name.</summary>
    string Name { get; }

    /// <summary>Optional human-readable title.</summary>
    string? Title { get; }

    /// <summary>Free-text description shown to clients.</summary>
    string Description { get; }

    /// <summary>JSON Schema describing the <c>arguments</c> object accepted by the tool.</summary>
    JsonElement InputSchema { get; }

    /// <summary>
    /// Optional JSON Schema describing the structured output. When present,
    /// the runtime validates <see cref="McpToolCallResult.StructuredContent"/> against it.
    /// </summary>
    JsonElement? OutputSchema { get; }

    /// <summary>
    /// MCP <c>annotations</c> map (readOnlyHint, destructiveHint, idempotentHint, openWorldHint,
    /// title-overrides, etc). Free-form per MCP spec 2025-06-18.
    /// </summary>
    IReadOnlyDictionary<string, object?> Annotations { get; }

    ValueTask<McpToolCallResult> InvokeAsync(McpToolCallRequest request, CancellationToken ct);
}

public sealed record McpToolCallRequest(
    string Name,
    JsonElement Arguments,
    IMcpServerSession Session);

public sealed record McpToolCallResult(
    IReadOnlyList<McpContentBlock> Content,
    bool IsError,
    JsonElement? StructuredContent)
{
    public static McpToolCallResult Text(string value, bool isError = false) =>
        new([new McpContentBlock.Text(value)], isError, null);

    public static McpToolCallResult Structured(JsonElement structured, string? humanText = null)
    {
        // content non deve mai essere vuoto: includiamo sempre un blocco testo
        // (humanText o il JSON dell'output) accanto a structuredContent. Alcuni
        // client MCP rifiutano un result senza content testuale.
        var text = humanText ?? structured.GetRawText();
        return new([new McpContentBlock.Text(text)], IsError: false, structured);
    }

    public static McpToolCallResult Error(string message) =>
        new([new McpContentBlock.Text(message)], IsError: true, null);
}

/// <summary>
/// Discriminated union of MCP content block kinds. Serializzato col discriminator
/// "type" e i nomi di campo dello spec MCP: {"type":"text","text":"..."} ecc.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(Text), "text")]
[JsonDerivedType(typeof(Image), "image")]
[JsonDerivedType(typeof(Resource), "resource")]
public abstract record McpContentBlock
{
    public sealed record Text([property: JsonPropertyName("text")] string Value) : McpContentBlock;
    public sealed record Image(
        [property: JsonPropertyName("mimeType")] string MimeType,
        [property: JsonPropertyName("data")] ReadOnlyMemory<byte> Data) : McpContentBlock;
    public sealed record Resource(
        [property: JsonPropertyName("uri")] Uri Uri,
        [property: JsonPropertyName("mimeType")] string? MimeType) : McpContentBlock;
}
