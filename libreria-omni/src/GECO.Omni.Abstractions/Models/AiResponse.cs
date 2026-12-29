using System.Text.Json.Serialization;

namespace GECO.Omni.Abstractions;

public sealed record AiResponse
{
    [JsonPropertyName("id")] public string Id { get; init; } = null!;
    [JsonPropertyName("text")] public string? Text { get; init; }
    [JsonPropertyName("status")] public string? Status { get; init; }
    [JsonPropertyName("usage")] public AiUsage? Usage { get; init; }

    /// <summary>Il modello che ha risposto davvero (di norma la versione con la data); null se il provider non lo dice.</summary>
    [JsonPropertyName("model")] public string? Model { get; init; }

    /// <summary>Il livello di servizio applicato dal fornitore (può differire da quello chiesto); null se non lo dice.</summary>
    [JsonPropertyName("serviceTier")] public string? ServiceTier { get; init; }
    [JsonPropertyName("toolCalls")] public IReadOnlyList<AiToolCall> ToolCalls { get; init; } = [];
}
