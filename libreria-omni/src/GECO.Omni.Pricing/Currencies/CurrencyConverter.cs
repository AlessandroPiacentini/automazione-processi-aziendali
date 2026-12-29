namespace GECO.Omni.Pricing.Currencies;

/// <summary>
/// Static USD to EUR converter. The rate is hard-coded; for production-grade
/// reporting consider injecting a different <see cref="IModelPricingProvider"/>
/// that pulls live rates.
/// </summary>
public static class CurrencyConverter
{
    /// <summary>Fixed USD to EUR conversion rate. Update periodically.</summary>
    public const decimal UsdToEurRate = 0.92m;

    public static decimal UsdToEur(decimal usd) => usd * UsdToEurRate;
}
