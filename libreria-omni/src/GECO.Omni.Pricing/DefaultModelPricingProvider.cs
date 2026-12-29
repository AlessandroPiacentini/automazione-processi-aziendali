using GECO.Omni.Pricing.Providers.OpenAi;

namespace GECO.Omni.Pricing;

/// <summary>
/// Opzioni del listino: i <b>provider locali</b> e la <b>sovrascrittura</b> dei prezzi.
/// </summary>
public sealed class ModelPricingOptions
{
    /// <summary>
    /// I provider locali (nessun costo per chiamata): il loro prezzo è <b>noto e uguale a zero</b>, non «sconosciuto». Default: <c>ollama</c>.
    /// Una sola regola per chi legge il listino: <c>null</c> vuol dire «non so quanto costa», mai «gratis».
    /// </summary>
    public HashSet<string> LocalProviders { get; } = new(StringComparer.OrdinalIgnoreCase) { "ollama" };

    private readonly Dictionary<string, ModelPricing> _overrides = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Dichiara un provider come locale.</summary>
    public ModelPricingOptions Local(string provider)
    {
        LocalProviders.Add(provider);
        return this;
    }

    /// <summary>
    /// Sovrascrive (o aggiunge) il prezzo di un modello, in USD per milione di token. Vince sul listino di default.
    /// Per leggerli da una sezione di configurazione, l'applicazione li imposta da qui: il pacchetto non dipende da <c>IConfiguration</c>.
    /// </summary>
    public ModelPricingOptions Set(
        string provider, string model, decimal inputPer1MUsd, decimal outputPer1MUsd,
        decimal? cachedInputPer1MUsd = null, decimal? cacheWritePer1MUsd = null)
    {
        _overrides[Chiave(provider, model)] = new ModelPricing(provider, model, inputPer1MUsd, outputPer1MUsd, cachedInputPer1MUsd, cacheWritePer1MUsd);
        return this;
    }

    internal ModelPricing? OverrideFor(string provider, string model) =>
        _overrides.TryGetValue(Chiave(provider, model), out var p) ? p : null;

    private static string Chiave(string provider, string model) => provider.Trim().ToLowerInvariant() + "/" + model.Trim();
}

/// <summary>
/// Default <see cref="IModelPricingProvider"/>. Ordine: sovrascritture, provider locali (prezzo zero), tabelle per provider.
/// Oggi è popolato solo OpenAI; Anthropic e Google sono accettati come provider ma restituiscono null (prezzo sconosciuto).
/// </summary>
public sealed class DefaultModelPricingProvider(ModelPricingOptions? options = null) : IModelPricingProvider
{
    private readonly ModelPricingOptions _options = options ?? new ModelPricingOptions();

    public ModelPricing? GetPricing(string provider, string model)
    {
        if (string.IsNullOrEmpty(provider) || string.IsNullOrEmpty(model)) return null;

        if (_options.OverrideFor(provider, model) is { } sovrascritto) return sovrascritto;

        // Un provider locale non costa: il prezzo è noto e vale zero (non «sconosciuto»).
        if (_options.LocalProviders.Contains(provider))
            return new ModelPricing(provider, model, 0m, 0m, 0m, 0m);

        return provider.ToLowerInvariant() switch
        {
            "openai" => OpenAiPricing.Get(model),
            _ => null,
        };
    }
}
