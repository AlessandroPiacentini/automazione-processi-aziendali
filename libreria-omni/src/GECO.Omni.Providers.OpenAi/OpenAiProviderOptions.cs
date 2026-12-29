using GECO.Omni.Abstractions;

namespace GECO.Omni.Providers.OpenAi;

public sealed class OpenAiProviderOptions
{
    public string ApiKey { get; set; } = string.Empty;
    public string Model { get; set; } = "gpt-4.1-mini";
    public string? Instructions { get; set; }
    public float? Temperature { get; set; }
    public int? MaxOutputTokens { get; set; }

    /// <summary>
    /// Livello di ragionamento predefinito, per le richieste che non lo indicano. Adattato ai livelli
    /// ammessi dal modello (<see cref="AiModelCapabilities"/>); ignorato dai modelli che non ragionano.
    /// </summary>
    public AiReasoningEffortLevel? ReasoningEffort { get; set; }

    /// <summary>Verbosity predefinita (da gpt-5), per le richieste che non la indicano.</summary>
    public AiVerbosity? Verbosity { get; set; }

    /// <summary>
    /// Tempo massimo di una singola chiamata HTTP. Null: il default dell'SDK (100 secondi). Con i modelli
    /// di ragionamento a livello alto una risposta può richiedere minuti: alzarlo, non abbassarlo.
    /// </summary>
    public TimeSpan? NetworkTimeout { get; set; }

    /// <summary>
    /// Tentativi ripetuti dall'SDK su 408, 429 e 5xx (backoff esponenziale, rispetta Retry-After).
    /// Null: il default dell'SDK (3). 0 disattiva i tentativi.
    /// </summary>
    public int? MaxRetries { get; set; }

    /// <summary>
    /// Endpoint alternativo compatibile con le API OpenAI (es. "https://openrouter.ai/api/v1").
    /// Null = usa l'endpoint ufficiale OpenAI.
    /// </summary>
    public string? BaseUrl { get; set; }
}
