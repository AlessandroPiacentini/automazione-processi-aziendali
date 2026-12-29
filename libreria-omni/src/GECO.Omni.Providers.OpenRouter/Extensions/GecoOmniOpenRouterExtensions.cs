using GECO.Omni.Abstractions;
using GECO.Omni.Providers.ChatCompletions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace GECO.Omni.Providers.OpenRouter.Extensions;

/// <summary>
/// DI registration extensions for the OpenRouter provider.
/// </summary>
public static class GecoOmniOpenRouterExtensions
{
    /// <summary>
    /// Registers the OpenRouter provider as <see cref="IAiResponsesClient"/> with key <c>"openrouter"</c>.
    /// <para>
    /// OpenRouter proxies requests to any hosted model (Anthropic, Google, Mistral, …) via an
    /// OpenAI-compatible Chat Completions endpoint, handling per-provider translation automatically.
    /// </para>
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configure">Optional delegate to configure <see cref="OpenRouterProviderOptions"/>.</param>
    /// <param name="getApiKey">
    /// Optional runtime API-key factory (e.g. reads from a secret store per-tenant).
    /// Falls back to <see cref="OpenRouterProviderOptions.ApiKey"/> when null.
    /// </param>
    /// <param name="providerKey">
    /// Keyed service name used to resolve this client. Default: <c>"openrouter"</c>.
    /// </param>
    public static IServiceCollection AddOpenRouterProvider(
        this IServiceCollection             services,
        Action<OpenRouterProviderOptions>?  configure   = null,
        Func<IServiceProvider, string>?     getApiKey   = null,
        string                              providerKey = "openrouter")
    {
        services.TryAddSingleton(_ =>
        {
            var opts = new OpenRouterProviderOptions();
            configure?.Invoke(opts);
            return opts;
        });

        services.AddKeyedSingleton<IAiResponsesClient>(providerKey, (sp, _) =>
        {
            var routerOpts = sp.GetRequiredService<OpenRouterProviderOptions>();

            var chatOpts = new ChatCompletionsProviderOptions
            {
                ApiKey          = routerOpts.ApiKey,
                Model           = routerOpts.Model,
                BaseUrl         = routerOpts.BaseUrl,
                Instructions    = routerOpts.Instructions,
                Temperature     = routerOpts.Temperature,
                MaxOutputTokens = routerOpts.MaxOutputTokens,
                Seed            = routerOpts.Seed,
                ExtraBody       = CostruisciExtraBody(routerOpts),
            };

            Func<string> keyGetter = getApiKey is not null
                ? () => getApiKey(sp)
                : () => routerOpts.ApiKey;

            var sink   = sp.GetService<IAiUsageSink>();
            var logger = sp.GetService<ILogger<ChatCompletionsClient>>();

            return new ChatCompletionsClient(chatOpts, keyGetter, logger, sink, providerKey);
        });

        return services;
    }

    /// <summary>
    /// D1.2 — <c>provider.order</c>/<c>provider.allow_fallbacks</c> sono estensioni OpenRouter, non nel
    /// contratto OpenAI-compatible: nessuna proprietà su <c>ChatCompletionOptions</c> le rappresenta,
    /// quindi viaggiano come JSON extra (vedi <c>ChatCompletionsClient.BuildChatOptions</c>). Nullo se
    /// né <see cref="OpenRouterProviderOptions.ProviderOrder"/> né
    /// <see cref="OpenRouterProviderOptions.AllowFallbacks"/> sono impostati — nessun corpo extra inviato,
    /// comportamento invariato.
    /// </summary>
    private static IReadOnlyDictionary<string, object?>? CostruisciExtraBody(OpenRouterProviderOptions routerOpts)
    {
        if (routerOpts.ProviderOrder is null && routerOpts.AllowFallbacks is null)
            return null;

        var provider = new Dictionary<string, object?>();
        if (routerOpts.ProviderOrder is not null) provider["order"] = routerOpts.ProviderOrder;
        if (routerOpts.AllowFallbacks is not null) provider["allow_fallbacks"] = routerOpts.AllowFallbacks.Value;

        return new Dictionary<string, object?> { ["provider"] = provider };
    }
}
