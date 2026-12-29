namespace GECO.Omni.Pricing;

/// <summary>
/// Resolves <see cref="ModelPricing"/> entries by provider + model name.
/// Implementations may consult multiple sources (built-in tables, JSON
/// overrides loaded from a bundle, remote pricing APIs).
/// </summary>
public interface IModelPricingProvider
{
    /// <summary>
    /// Returns pricing for <paramref name="provider"/> + <paramref name="model"/>,
    /// or null when the combination is unknown.
    /// </summary>
    /// <param name="provider">e.g. <c>openai</c>, <c>anthropic</c>, <c>google</c>.</param>
    /// <param name="model">e.g. <c>gpt-4.1</c>, <c>claude-sonnet-4-5</c>.</param>
    ModelPricing? GetPricing(string provider, string model);

    /// <summary>True if a pricing entry is available for the pair.</summary>
    bool IsKnown(string provider, string model) => GetPricing(provider, model) is not null;
}
