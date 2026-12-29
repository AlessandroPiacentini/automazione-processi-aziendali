using System.Text.Json.Serialization;

namespace GECO.Omni.Abstractions;

/// <summary>
/// Token consumati da una chiamata. Come nell'API OpenAI, i dettagli sono sottoinsiemi dei totali:
/// <see cref="CachedInputTokens"/> e <see cref="CacheWriteInputTokens"/> sono già contati in
/// <see cref="InputTokens"/>, <see cref="ReasoningTokens"/> è già contato in <see cref="OutputTokens"/>.
/// Chi calcola un costo li usa per applicare le tariffe diverse, non per sommarli.
/// </summary>
public sealed record AiUsage
{
    [JsonPropertyName("inputTokens")] public int InputTokens { get; init; }
    [JsonPropertyName("outputTokens")] public int OutputTokens { get; init; }

    /// <summary>Input letto dalla cache del prompt (tariffa ridotta).</summary>
    [JsonPropertyName("cachedInputTokens")] public int CachedInputTokens { get; init; }

    /// <summary>Input scritto in cache (da gpt-5.6: tariffa maggiorata, 1,25× l'input).</summary>
    [JsonPropertyName("cacheWriteInputTokens")] public int CacheWriteInputTokens { get; init; }

    /// <summary>Token di ragionamento: non compaiono nella risposta ma si pagano come output.</summary>
    [JsonPropertyName("reasoningTokens")] public int ReasoningTokens { get; init; }

    /// <summary>Vero se la risposta non è stata chiesta al provider ma riusata da una cache delle risposte (F0.4): costa 0 e non conta come chiamata; i token sono quelli della chiamata originale, solo informativi.</summary>
    [JsonPropertyName("fromCache")] public bool FromCache { get; init; }

    [JsonIgnore] public int TotalTokens => InputTokens + OutputTokens;
}
