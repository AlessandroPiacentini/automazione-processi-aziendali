using GECO.Omni.Abstractions;
using GECO.Omni.Providers.OpenAi.Catalog;

namespace GECO.Omni.Pricing.Providers.OpenAi;

/// <summary>
/// Prezzi OpenAI (USD per 1,000,000 tokens, tariffa Standard). La fonte è <see cref="AiModelCatalog"/>:
/// ogni scheda porta il suo <see cref="AiModelPrice"/> (developers.openai.com/api/docs/pricing, verificato
/// il 2026-09-30). Qui restano solo i modelli usciti dal listino ma ancora presenti in qualche configurazione.
///
/// <para>
/// Non coperti: Batch e Flex (metà prezzo), Fast/Ultrafast (doppio o più), la maggiorazione del 10% per la
/// data residency sui modelli usciti dal 5 marzo 2026. Il prezzo di gpt-5.6-sol è promozionale «almeno
/// fino al 21 novembre 2026»: ricontrollarlo dopo quella data.
/// </para>
/// </summary>
public static class OpenAiPricing
{
    public const string ProviderId = "openai";

    /// <summary>Soglia del contesto lungo: oltre 272.000 token di input l'intera richiesta costa di più.</summary>
    public const int LongContextThreshold = AiModelPrice.LongContextThreshold;

    /// <summary>
    /// Returns the canonical pricing for <paramref name="model"/>, or null when unknown.
    /// Accetta gli snapshot datati (<c>gpt-4.1-2025-04-14</c> → <c>gpt-4.1</c>).
    /// </summary>
    public static ModelPricing? Get(string model)
    {
        if (string.IsNullOrWhiteSpace(model)) return null;

        var prezzo = AiModelCatalog.Find(model)?.Price
                     ?? (FuoriListino.TryGetValue(model.Trim(), out var p) ? p : null);
        if (prezzo is null) return null;

        return new ModelPricing(ProviderId, model, prezzo.Input, prezzo.Output, prezzo.CachedInput, prezzo.CacheWrite,
            prezzo.LongContext ? LongContextThreshold : null,
            prezzo.LongContext ? 2m : 1m,
            prezzo.LongContext ? 1.5m : 1m);
    }

    /// <summary>All known model identifiers (canonical form).</summary>
    public static IEnumerable<string> KnownModels =>
        AiModelCatalog.All.Where(m => m.Price is not null).Select(m => m.Id).Concat(FuoriListino.Keys);

    // Non più nel listino OpenAI: valori della tabella precedente (agosto 2025).
    private static readonly Dictionary<string, AiModelPrice> FuoriListino = new(StringComparer.OrdinalIgnoreCase)
    {
        ["o1-mini"] = new(1.10m, null, 4.40m),
        ["gpt-4-turbo"] = new(10.00m, null, 30.00m),
    };
}
