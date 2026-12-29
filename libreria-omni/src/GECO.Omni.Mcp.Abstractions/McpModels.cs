using System.Text.Json;
using System.Text.Json.Serialization;

namespace GECO.Omni.Mcp.Abstractions;

/// <summary>Server-info returned by the server during <c>initialize</c>.</summary>
public sealed record McpServerInfo(
    [property: JsonPropertyName("name")]    string Name,
    [property: JsonPropertyName("version")] string Version);

/// <summary>
/// Capabilities advertised by the server during <c>initialize</c>. Each property
/// represents a feature group the server supports (tools, resources, prompts).
/// </summary>
public sealed record McpServerCapabilities(
    [property: JsonPropertyName("tools")]     McpFeatureCapability? Tools,
    [property: JsonPropertyName("resources")] McpFeatureCapability? Resources,
    [property: JsonPropertyName("prompts")]   McpFeatureCapability? Prompts,
    [property: JsonPropertyName("logging")]   JsonElement? Logging);

public sealed record McpFeatureCapability(
    [property: JsonPropertyName("listChanged")] bool ListChanged);

/// <summary>Tool descriptor returned by <c>tools/list</c>.</summary>
public sealed record McpToolDescriptor(
    [property: JsonPropertyName("name")]         string Name,
    [property: JsonPropertyName("title")]        string? Title,
    [property: JsonPropertyName("description")]  string? Description,
    [property: JsonPropertyName("inputSchema")]  JsonElement InputSchema,
    [property: JsonPropertyName("outputSchema")] JsonElement? OutputSchema,
    [property: JsonPropertyName("annotations")]  IReadOnlyDictionary<string, object?>? Annotations);

/// <summary>Resource descriptor returned by <c>resources/list</c>.</summary>
public sealed record McpResourceDescriptor(
    [property: JsonPropertyName("uri")]         string Uri,
    [property: JsonPropertyName("name")]        string? Name,
    [property: JsonPropertyName("description")] string? Description,
    [property: JsonPropertyName("mimeType")]    string? MimeType);

public sealed record McpResourceContent(
    [property: JsonPropertyName("uri")]      string Uri,
    [property: JsonPropertyName("mimeType")] string? MimeType,
    [property: JsonPropertyName("text")]     string? Text,
    [property: JsonPropertyName("blob")]     string? Blob);
