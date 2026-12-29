using GECO.Omni.Abstractions;
using GECO.Omni.Providers.ChatCompletions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace GECO.Omni.Providers.OpenAi;

public static class GecoOmniOpenAiExtensions
{
    /// <summary>
    /// Registers the OpenAI provider as <see cref="IAiResponsesClient"/> with key <paramref name="providerKey"/>.
    /// <para>
    /// When <see cref="OpenAiProviderOptions.BaseUrl"/> is set, the provider falls back to the
    /// OpenAI-compatible Chat Completions endpoint via <see cref="ChatCompletionsClient"/>
    /// (e.g. Azure OpenAI, LM Studio). Otherwise the native Responses API is used.
    /// </para>
    /// </summary>
    public static IServiceCollection AddOpenAiProvider(
        this IServiceCollection         services,
        Action<OpenAiProviderOptions>?  configure   = null,
        Func<IServiceProvider, string>? getApiKey   = null,
        string                          providerKey = "openai")
    {
        services.TryAddSingleton(_ =>
        {
            var opts = new OpenAiProviderOptions();
            configure?.Invoke(opts);
            return opts;
        });

        services.AddKeyedSingleton<IAiResponsesClient>(providerKey, (sp, _) =>
        {
            var opts = sp.GetRequiredService<OpenAiProviderOptions>();
            var sink = sp.GetService<IAiUsageSink>();

            Func<string> keyGetter = getApiKey is not null
                ? () => getApiKey(sp)
                : () => opts.ApiKey;

            // Custom BaseUrl → endpoint is not the official OpenAI Responses API;
            // delegate to the shared ChatCompletions adapter.
            if (!string.IsNullOrWhiteSpace(opts.BaseUrl))
            {
                var ccOpts = new ChatCompletionsProviderOptions
                {
                    ApiKey          = opts.ApiKey,
                    Model           = opts.Model,
                    BaseUrl         = opts.BaseUrl,
                    Instructions    = opts.Instructions,
                    Temperature     = opts.Temperature,
                    MaxOutputTokens = opts.MaxOutputTokens,
                };
                var ccLogger = sp.GetService<ILogger<ChatCompletionsClient>>();
                return new ChatCompletionsClient(ccOpts, keyGetter, ccLogger, sink, providerKey);
            }

            var logger = sp.GetService<ILogger<OpenAiResponsesClient>>();
            return new OpenAiResponsesClient(opts, keyGetter, logger, sink, providerKey);
        });

        return services;
    }
}
