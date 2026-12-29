using System.Text.Json.Serialization;

namespace GECO.Omni.Abstractions;

/// <summary>
/// Livello di ragionamento richiesto al modello. I valori numerici sono fissati: Low/Medium/High
/// esistevano già come 0/1/2 e restano tali, così i JSON serializzati prima non cambiano significato.
/// Non tutti i modelli accettano tutti i livelli: il provider adatta la richiesta con
/// <see cref="AiModelCapabilities"/> (livello più vicino fra quelli ammessi).
/// </summary>
public enum AiReasoningEffortLevel
{
    Low = 0,
    Medium = 1,
    High = 2,
    /// <summary>Nessun ragionamento (gpt-5.1 e successivi, non tutti). L'unico livello con cui i modelli di ragionamento accettano <c>temperature</c>.</summary>
    None = 3,
    /// <summary>Solo gpt-5 (agosto 2025).</summary>
    Minimal = 4,
    /// <summary>«xhigh», da gpt-5.2.</summary>
    XHigh = 5,
    /// <summary>«max», da gpt-5.6.</summary>
    Max = 6,
}

/// <summary>Riassunto del ragionamento restituito dal modello (reasoning.summary).</summary>
public enum AiReasoningSummary { Auto, Concise, Detailed }

public sealed record AiReasoningOptions
{
    [JsonPropertyName("effortLevel")] public AiReasoningEffortLevel EffortLevel { get; set; } = AiReasoningEffortLevel.Medium;

    /// <summary>Se valorizzato, chiede il riassunto del ragionamento. Null: nessun riassunto.</summary>
    [JsonPropertyName("summary")] public AiReasoningSummary? Summary { get; set; }

    public static AiReasoningOptions None => new() { EffortLevel = AiReasoningEffortLevel.None };
    public static AiReasoningOptions Minimal => new() { EffortLevel = AiReasoningEffortLevel.Minimal };
    public static AiReasoningOptions Low => new() { EffortLevel = AiReasoningEffortLevel.Low };
    public static AiReasoningOptions Medium => new() { EffortLevel = AiReasoningEffortLevel.Medium };
    public static AiReasoningOptions High => new() { EffortLevel = AiReasoningEffortLevel.High };
    public static AiReasoningOptions XHigh => new() { EffortLevel = AiReasoningEffortLevel.XHigh };
    public static AiReasoningOptions Max => new() { EffortLevel = AiReasoningEffortLevel.Max };
}
