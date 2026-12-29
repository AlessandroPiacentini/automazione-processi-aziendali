using System.Text.Json.Serialization;

namespace GECO.Omni.Abstractions;

public enum AiResponseFormatKind { Text, JsonObject, JsonSchema }

public sealed record AiResponseFormat
{
    [JsonPropertyName("kind")] public AiResponseFormatKind Kind { get; init; }
    [JsonPropertyName("schemaName")] public string? SchemaName { get; init; }
    [JsonPropertyName("schemaJson")] public string? SchemaJson { get; init; }
    [JsonPropertyName("schemaDescription")] public string? SchemaDescription { get; init; }
    [JsonPropertyName("strict")] public bool Strict { get; init; }

    public static AiResponseFormat Text() =>
        new() { Kind = AiResponseFormatKind.Text };

    public static AiResponseFormat JsonObject() =>
        new() { Kind = AiResponseFormatKind.JsonObject };

    public static AiResponseFormat JsonSchema(
        string name, string schemaJson, string? description = null, bool strict = false) =>
        new()
        {
            Kind = AiResponseFormatKind.JsonSchema,
            SchemaName = name,
            SchemaJson = schemaJson,
            SchemaDescription = description,
            Strict = strict,
        };
}
