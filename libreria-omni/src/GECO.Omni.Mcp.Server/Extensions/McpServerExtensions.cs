using GECO.Omni.Mcp.Abstractions;
using GECO.Omni.Mcp.Server.Security;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GECO.Omni.Mcp.Server.Extensions;

public static class McpServerExtensions
{
    /// <summary>
    /// Registers the MCP server runtime as an <see cref="IHostedService"/>.
    /// The transport must be registered separately (TryAddSingleton an
    /// <see cref="IMcpTransport"/> impl from one of the Transport.* assemblies).
    /// </summary>
    public static IServiceCollection AddMcpServer(
        this IServiceCollection services,
        Action<McpServerOptions>? configure = null)
    {
        if (configure is not null) services.Configure(configure);
        services.TryAddSingleton(sp => sp.GetRequiredService<IOptions<McpServerOptions>>().Value);

        services.TryAddSingleton<IPolicyGate, AllowAllPolicyGate>();
        services.TryAddSingleton<IAuditSink, NullAuditSink>();
        services.TryAddSingleton<IPrincipalResolver, AnonymousPrincipalResolver>();
        services.TryAddSingleton<SecretScrubber>();

        services.AddSingleton<McpServerRuntime>(sp => new McpServerRuntime(
            transport: sp.GetRequiredService<IMcpTransport>(),
            tools:     sp.GetServices<IMcpServerTool>(),
            options:   sp.GetRequiredService<McpServerOptions>(),
            policy:    sp.GetRequiredService<IPolicyGate>(),
            audit:     sp.GetRequiredService<IAuditSink>(),
            logger:    sp.GetRequiredService<ILogger<McpServerRuntime>>(),
            scrubber:  sp.GetRequiredService<SecretScrubber>(),
            resourceProviders: sp.GetServices<IMcpServerResourceProvider>()));

        services.AddHostedService<McpServerHostedService>();

        return services;
    }

    /// <summary>Registers an <see cref="IMcpServerTool"/> implementation.</summary>
    public static IServiceCollection AddMcpServerTool<TTool>(this IServiceCollection services)
        where TTool : class, IMcpServerTool
    {
        services.AddSingleton<IMcpServerTool, TTool>();
        return services;
    }
}

internal sealed class McpServerHostedService : IHostedService
{
    private readonly McpServerRuntime _runtime;

    public McpServerHostedService(McpServerRuntime runtime) => _runtime = runtime;

    public Task StartAsync(CancellationToken ct) => _runtime.StartAsync(ct);
    public Task StopAsync(CancellationToken ct)  => _runtime.StopAsync(ct);
}
