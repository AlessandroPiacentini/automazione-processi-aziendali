using System.Text.Json.Serialization;

namespace GECO.Omni.Abstractions;

public enum AiTruncationMode { Auto, Disabled }

/// <summary>Lunghezza della risposta (text.verbosity), da gpt-5. Ignorata dai modelli che non la supportano.</summary>
public enum AiVerbosity { Low, Medium, High }

/// <summary>
/// Livello di servizio (service_tier). <see cref="Flex"/> costa la metà ma è più lento e può
/// rispondere 429 per mancanza di risorse; <see cref="Default"/> è il livello standard.
/// </summary>
public enum AiServiceTier { Auto, Default, Flex }

public sealed record AiRequestOptions
{
    [JsonPropertyName("model")] public string? Model { get; set; }
    [JsonPropertyName("instructions")] public string? Instructions { get; set; }
    [JsonPropertyName("temperature")] public float? Temperature { get; set; }
    // D1.2: opt-in, additivo — null per ogni provider che
    // non lo consuma (nessuna rottura). Best-effort: né OpenAI né i provider proxy (OpenRouter)
    // garantiscono determinismo bit-per-bit nemmeno a temperature=0 e seed fissato, ma riduce la
    // varianza che il chiamante NON ha introdotto deliberatamente — non un sostituto della misura.
    [JsonPropertyName("seed")] public long? Seed { get; set; }
    [JsonPropertyName("maxOutputTokens")] public int? MaxOutputTokens { get; set; }
    [JsonPropertyName("previousResponseId")] public string? PreviousResponseId { get; set; }
    [JsonPropertyName("messages")] public List<AiMessage>? Messages { get; set; }
    [JsonPropertyName("functionCallOutputs")] public List<AiFunctionCallOutput>? FunctionCallOutputs { get; set; }
    [JsonPropertyName("tools")] public List<AiTool>? Tools { get; set; }
    [JsonPropertyName("toolChoice")] public AiToolChoice? ToolChoice { get; set; }
    [JsonPropertyName("reasoning")] public AiReasoningOptions? Reasoning { get; set; }
    [JsonPropertyName("responseFormat")] public AiResponseFormat? ResponseFormat { get; set; }
    [JsonPropertyName("truncationMode")] public AiTruncationMode? TruncationMode { get; set; }
    [JsonPropertyName("storeOutput")] public bool? StoreOutput { get; set; }
    [JsonPropertyName("metadata")] public Dictionary<string, string>? Metadata { get; set; }
    [JsonPropertyName("verbosity")] public AiVerbosity? Verbosity { get; set; }
    [JsonPropertyName("serviceTier")] public AiServiceTier? ServiceTier { get; set; }
    // Chiave con cui OpenAI raggruppa le richieste per la cache del prompt: richieste con lo stesso
    // prefisso e la stessa chiave finiscono sulla stessa macchina e leggono la cache più spesso.
    [JsonPropertyName("promptCacheKey")] public string? PromptCacheKey { get; set; }
}
