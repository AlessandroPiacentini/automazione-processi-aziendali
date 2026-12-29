using System.Text.Json.Serialization;

namespace GECO.Omni.Core;

/// <summary>
/// Configurazione di un singolo agent, letta da <c>GECOOmni:Agents:&lt;name&gt;</c>.
/// </summary>
public sealed record AgentConfiguration
{
    [JsonPropertyName("provider")] public string? Provider { get; set; }
    [JsonPropertyName("model")] public string? Model { get; set; }
    [JsonPropertyName("maxTurns")] public int MaxTurns { get; set; } = 5;
    [JsonPropertyName("systemInstructions")] public string? SystemInstructions { get; set; }
    [JsonPropertyName("toolUsagePolicy")] public string? ToolUsagePolicy { get; set; }
    [JsonPropertyName("toolChoice")] public string? ToolChoice { get; set; }
    [JsonPropertyName("tools")] public string[] Tools { get; set; } = [];
}

public sealed record CollectionDefinition
{
    [JsonPropertyName("name")] public string Name { get; set; } = null!;
    [JsonPropertyName("description")] public string? Description { get; set; }
    [JsonPropertyName("aliases")] public string[] Aliases { get; set; } = [];
    [JsonPropertyName("properties")] public PropertyDefinition[] Properties { get; set; } = [];
}

public sealed record PropertyDefinition
{
    [JsonPropertyName("name")] public string Name { get; set; } = null!;
    [JsonPropertyName("description")] public string? Description { get; set; }
}

public sealed record RedisHashDefinition
{
    [JsonPropertyName("name")] public string Name { get; set; } = null!;
    [JsonPropertyName("key")] public string Key { get; set; } = null!;
    [JsonPropertyName("description")] public string? Description { get; set; }
    [JsonPropertyName("aliases")] public string[] Aliases { get; set; } = [];
    [JsonPropertyName("properties")] public PropertyDefinition[] Properties { get; set; } = [];
}
