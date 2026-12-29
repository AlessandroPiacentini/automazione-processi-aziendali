using GECO.Omni.Pricing;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>DI extensions for the model pricing catalog.</summary>
public static class PricingExtensions
{
    /// <summary>
    /// Registers <see cref="DefaultModelPricingProvider"/> as the singleton
    /// <see cref="IModelPricingProvider"/>. Idempotent. <paramref name="configure"/> dichiara i provider locali (prezzo zero, default <c>ollama</c>)
    /// e le sovrascritture dei prezzi (<see cref="ModelPricingOptions.Set"/>).
    /// </summary>
    public static IServiceCollection AddModelPricing(this IServiceCollection services, Action<ModelPricingOptions>? configure = null)
    {
        var opzioni = new ModelPricingOptions();
        configure?.Invoke(opzioni);
        services.TryAddSingleton(opzioni);
        services.TryAddSingleton<IModelPricingProvider, DefaultModelPricingProvider>();
        return services;
    }
}
