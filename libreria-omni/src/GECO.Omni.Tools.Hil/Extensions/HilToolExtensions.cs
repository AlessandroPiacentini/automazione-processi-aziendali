using GECO.Omni.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GECO.Omni.Tools.Hil.Extensions;

public static class HilToolExtensions
{
    /// <summary>
    /// Registers the HIL agent tool stack:
    /// <list type="bullet">
    ///   <item><description><see cref="HilContextAccessor"/> (scoped) implementing <see cref="IHilContextAccessor"/>.</description></item>
    ///   <item><description><see cref="AskUserQuestionTool"/> as both <see cref="IAgentTool"/> and concrete type.</description></item>
    ///   <item><description><see cref="AgentQuestionExpiryWorker"/> as background service.</description></item>
    ///   <item><description><see cref="InMemoryAgentQuestionStore"/> as the default <see cref="IAgentQuestionStore"/> (registered with TryAdd — consumers can pre-register their own Mongo/SQL/Redis impl to override).</description></item>
    /// </list>
    /// </summary>
    public static IServiceCollection AddHilTool(this IServiceCollection services)
    {
        services.TryAddScoped<HilContextAccessor>();
        services.TryAddScoped<IHilContextAccessor>(sp => sp.GetRequiredService<HilContextAccessor>());
        services.TryAddSingleton<IAgentQuestionStore, InMemoryAgentQuestionStore>();

        services.AddScoped<AskUserQuestionTool>();
        services.AddScoped<IAgentTool>(sp => sp.GetRequiredService<AskUserQuestionTool>());

        services.AddHostedService<AgentQuestionExpiryWorker>();
        return services;
    }
}
