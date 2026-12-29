namespace GECO.Omni.Pricing;

/// <summary>
/// Pricing entry for a single model. All amounts in USD per 1,000,000 tokens.
/// Use <see cref="CalculateUsd(int,int)"/> / <see cref="CalculateEur(int,int)"/> for actual cost
/// given a token count.
/// </summary>
/// <param name="Provider">Provider id, e.g. <c>openai</c>.</param>
/// <param name="Model">Model id as requested by the caller.</param>
/// <param name="InputPricePer1MUsd">Tariffa dell'input.</param>
/// <param name="OutputPricePer1MUsd">Tariffa dell'output (compresi i token di ragionamento).</param>
/// <param name="CachedInputPricePer1MUsd">
/// Tariffa dell'input letto dalla cache del prompt. Null: il modello non ha una tariffa ridotta e
/// l'input in cache si paga come l'altro.
/// </param>
/// <param name="CacheWritePricePer1MUsd">
/// Tariffa dell'input scritto in cache (da gpt-5.6: 1,25× l'input). Null: la scrittura non costa di più.
/// </param>
/// <param name="LongContextThresholdTokens">
/// Oltre questo input (gpt-6: 272.000 token) l'intera richiesta si paga con i moltiplicatori di contesto
/// lungo. Null: nessuna tariffa di contesto lungo.
/// </param>
/// <param name="LongContextInputMultiplier">Moltiplicatore dell'input (anche in cache) oltre la soglia.</param>
/// <param name="LongContextOutputMultiplier">Moltiplicatore dell'output oltre la soglia.</param>
public sealed record ModelPricing(
    string Provider,
    string Model,
    decimal InputPricePer1MUsd,
    decimal OutputPricePer1MUsd,
    decimal? CachedInputPricePer1MUsd = null,
    decimal? CacheWritePricePer1MUsd = null,
    int? LongContextThresholdTokens = null,
    decimal LongContextInputMultiplier = 1m,
    decimal LongContextOutputMultiplier = 1m)
{
    /// <summary>Cost in USD for the given input/output token counts.</summary>
    public decimal CalculateUsd(int inputTokens, int outputTokens) =>
        CalculateUsd(inputTokens, outputTokens, cachedInputTokens: 0);

    /// <summary>
    /// Costo in USD con i dettagli dell'input. Come nell'API OpenAI, <paramref name="cachedInputTokens"/> e
    /// <paramref name="cacheWriteInputTokens"/> sono già compresi in <paramref name="inputTokens"/>; i token di
    /// ragionamento sono già compresi in <paramref name="outputTokens"/> e si pagano come output.
    /// </summary>
    public decimal CalculateUsd(int inputTokens, int outputTokens, int cachedInputTokens, int cacheWriteInputTokens = 0)
    {
        var lungo = LongContextThresholdTokens is { } soglia && inputTokens > soglia;
        var mIn = lungo ? LongContextInputMultiplier : 1m;
        var mOut = lungo ? LongContextOutputMultiplier : 1m;

        var cached = Math.Clamp(cachedInputTokens, 0, inputTokens);
        var scritti = Math.Clamp(cacheWriteInputTokens, 0, inputTokens - cached);
        var normali = inputTokens - cached - scritti;

        var costo =
            normali * InputPricePer1MUsd
            + cached * (CachedInputPricePer1MUsd ?? InputPricePer1MUsd)
            + scritti * (CacheWritePricePer1MUsd ?? InputPricePer1MUsd);

        return (costo * mIn + outputTokens * OutputPricePer1MUsd * mOut) / 1_000_000m;
    }

    /// <summary>Cost in EUR using the static USD->EUR converter.</summary>
    public decimal CalculateEur(int inputTokens, int outputTokens) =>
        Currencies.CurrencyConverter.UsdToEur(CalculateUsd(inputTokens, outputTokens));

    /// <summary>Costo in EUR con i dettagli dell'input (vedi <see cref="CalculateUsd(int,int,int,int)"/>).</summary>
    public decimal CalculateEur(int inputTokens, int outputTokens, int cachedInputTokens, int cacheWriteInputTokens = 0) =>
        Currencies.CurrencyConverter.UsdToEur(CalculateUsd(inputTokens, outputTokens, cachedInputTokens, cacheWriteInputTokens));
}
