using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace GECO.Omni.Providers.Anthropic.Cli.Extensions;

public static class AnthropicCliExtensions
{
    /// <summary>
    /// Registers the Claude CLI subprocess client using code-first configuration.
    /// </summary>
    public static IServiceCollection AddAnthropicCliClient(
        this IServiceCollection services,
        Action<ClaudeCliSettings>? configure = null)
    {
        services.TryAddSingleton(_ =>
        {
            var s = new ClaudeCliSettings();
            configure?.Invoke(s);
            return s;
        });

        services.TryAddSingleton<IClaudeCliClient>(sp =>
        {
            var settings = sp.GetRequiredService<ClaudeCliSettings>();
            var logger = sp.GetService<ILogger<ClaudeCliClient>>();
            return new ClaudeCliClient(settings, logger);
        });

        return services;
    }

    /// <summary>
    /// Registers the Claude CLI subprocess client, binding settings from
    /// <see cref="ClaudeCliSettings.SectionName"/> (<c>GECOOmni:Providers:Anthropic:Cli</c>).
    /// </summary>
    public static IServiceCollection AddAnthropicCliClient(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var settings = new ClaudeCliSettings();
        configuration.GetSection(ClaudeCliSettings.SectionName).Bind(settings);

        services.TryAddSingleton(settings);
        services.TryAddSingleton<IClaudeCliClient>(sp =>
        {
            var s = sp.GetRequiredService<ClaudeCliSettings>();
            var logger = sp.GetService<ILogger<ClaudeCliClient>>();
            return new ClaudeCliClient(s, logger);
        });

        return services;
    }
}
