namespace GECO.Omni.Providers.ChatCompletions;

/// <summary>
/// Configuration for <see cref="ChatCompletionsClient"/>.
/// Covers any endpoint that implements the OpenAI-compatible
/// <c>/v1/chat/completions</c> contract.
/// </summary>
public sealed class ChatCompletionsProviderOptions
{
    /// <summary>API key for the target endpoint.</summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>Default model identifier (provider-specific format).</summary>
    public string Model { get; set; } = string.Empty;

    /// <summary>
    /// Base URL of the Chat Completions endpoint.
    /// <c>null</c> targets the official OpenAI endpoint.
    /// Examples: <c>https://openrouter.ai/api/v1</c>, <c>https://my-azure.openai.azure.com/</c>.
    /// </summary>
    public string? BaseUrl { get; set; }

    /// <summary>Optional default system instructions prepended to every conversation.</summary>
    public string? Instructions { get; set; }

    /// <summary>Sampling temperature. <c>null</c> = use model default.</summary>
    public float? Temperature { get; set; }

    /// <summary>Maximum output tokens per response. <c>null</c> = use model default.</summary>
    public int? MaxOutputTokens { get; set; }

    /// <summary>
    /// Sampling seed (best-effort determinism — not guaranteed bit-for-bit, especially through a
    /// proxy like OpenRouter). <c>null</c> = no seed sent. Provider-level default, overridable per
    /// call via <see cref="GECO.Omni.Abstractions.AiRequestOptions.Seed"/>.
    /// </summary>
    public long? Seed { get; set; }

    /// <summary>
    /// D1.2 — top-level JSON properties merged into every
    /// request body, for endpoint-specific extensions the OpenAI-compatible SDK type doesn't model
    /// (e.g. OpenRouter's <c>provider</c> routing-preferences object). Deliberately generic/provider-
    /// agnostic here — <c>ChatCompletionsClient</c> targets any OpenAI-compatible endpoint, not just
    /// OpenRouter; a specific provider (e.g. <c>GECO.Omni.Providers.OpenRouter</c>) populates this from
    /// its own typed options. <c>null</c>/empty = no extra properties (comportamento invariato).
    /// </summary>
    public IReadOnlyDictionary<string, object?>? ExtraBody { get; set; }
}
