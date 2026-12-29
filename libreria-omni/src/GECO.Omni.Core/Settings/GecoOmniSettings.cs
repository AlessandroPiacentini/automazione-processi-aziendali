using System.Text.Json.Serialization;

namespace GECO.Omni.Core;

public record GecoOmniSettings
{
    public const string SectionName = "GECOOmni";
    public const string LegacySectionName = "GECOAgentic";

    [JsonPropertyName("apiKey")] public string ApiKey { get; set; } = null!;
    [JsonPropertyName("model")] public string Model { get; set; } = AiModels.Gpt41Mini;
    [JsonPropertyName("instructions")] public string? Instructions { get; set; }
    [JsonPropertyName("temperature")] public float? Temperature { get; set; }
    [JsonPropertyName("maxOutputTokens")] public int? MaxOutputTokens { get; set; }
    [JsonPropertyName("debug")] public bool Debug { get; set; }

    /// <summary>
    /// Dizionario di configurazioni agent per nome. Ogni entry produce un orchestratore
    /// recuperabile via <c>IAgentOrchestratorFactory.Create(name)</c>.
    /// </summary>
    [JsonPropertyName("agents")]
    public Dictionary<string, AgentConfiguration> Agents { get; set; }
        = new(StringComparer.OrdinalIgnoreCase);
}
