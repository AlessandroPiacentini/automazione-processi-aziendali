namespace GECO.Omni.Providers.OpenRouter;

/// <summary>
/// Configuration for the OpenRouter provider adapter.
/// OpenRouter proxies requests to any hosted model via an OpenAI-compatible
/// Chat Completions endpoint, handling provider-specific translation automatically.
/// <para>
/// Bind from <c>OpenRouter</c> in appsettings.json, or configure programmatically
/// via <c>AddOpenRouterProvider(configure)</c>.
/// </para>
/// </summary>
public sealed class OpenRouterProviderOptions
{
    /// <summary>
    /// OpenRouter API key. Obtain one at https://openrouter.ai/keys.
    /// </summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>
    /// Model identifier in OpenRouter <c>{provider}/{model}</c> format.
    /// Default: <c>anthropic/claude-sonnet-4-6</c>.
    /// Browse available models at https://openrouter.ai/models.
    /// </summary>
    public string Model { get; set; } = "anthropic/claude-sonnet-4-6";

    /// <summary>
    /// Optional default system instructions prepended to every conversation.
    /// </summary>
    public string? Instructions { get; set; }

    /// <summary>Sampling temperature. Null = use model default.</summary>
    public float? Temperature { get; set; }

    /// <summary>Maximum output tokens per response. Null = use model default.</summary>
    public int? MaxOutputTokens { get; set; }

    /// <summary>
    /// Sampling seed (best-effort determinism — OpenRouter forwards it to the underlying model when
    /// supported, no guarantee across providers/backends). Null = no seed sent.
    /// </summary>
    public long? Seed { get; set; }

    /// <summary>
    /// OpenRouter Chat Completions base URL.
    /// Default: <c>https://openrouter.ai/api/v1</c>.
    /// </summary>
    public string BaseUrl { get; set; } = "https://openrouter.ai/api/v1";

    /// <summary>
    /// Optional HTTP Referer header sent to OpenRouter for usage attribution.
    /// Set to your app URL or name (e.g. <c>https://myapp.com</c>).
    /// </summary>
    public string? HttpReferer { get; set; }

    /// <summary>
    /// Optional X-Title header sent to OpenRouter for display in rankings.
    /// </summary>
    public string? XTitle { get; set; }

    /// <summary>
    /// D1.2 — ordine di preferenza dei provider a valle
    /// (es. <c>["openai"]</c>), inviato come <c>provider.order</c> nel corpo della richiesta
    /// (estensione OpenRouter, non nel contratto OpenAI-compatible — vedi
    /// <see cref="ChatCompletions.ChatCompletionsProviderOptions.ExtraBody"/>). <c>null</c> = nessun
    /// pinning, comportamento di routing di default di OpenRouter. Da fissare solo per la durata di una
    /// misura di ripetibilità, non un parametro permanente del prodotto.
    /// </summary>
    public IReadOnlyList<string>? ProviderOrder { get; set; }

    /// <summary>
    /// D1.2 — se <c>false</c>, invia <c>provider.allow_fallbacks = false</c>: OpenRouter rifiuta la
    /// richiesta invece di silenziosamente instradarla a un provider diverso da
    /// <see cref="ProviderOrder"/> quando quello preferito non è disponibile. <c>null</c> = comportamento
    /// di default di OpenRouter (fallback consentito).
    /// </summary>
    public bool? AllowFallbacks { get; set; }
}
