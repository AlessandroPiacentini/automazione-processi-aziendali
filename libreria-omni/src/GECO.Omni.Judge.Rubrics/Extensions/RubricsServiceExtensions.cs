using GECO.Omni.Judge;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace GECO.Omni.Judge.Rubrics;

/// <summary>Extension methods per registrare il provider di rubriche da filesystem.</summary>
public static class RubricsServiceExtensions
{
    /// <summary>Registra <see cref="FileSystemRubricProvider"/> con opzioni bindate dalla sezione <c>GECOOmniJudge:Rubrics</c>.</summary>
    public static IServiceCollection AddFileSystemRubrics(this IServiceCollection services, IConfiguration config)
    {
        services.Configure<FileSystemRubricsOptions>(config.GetSection("GECOOmniJudge:Rubrics"));
        return RegisterProvider(services);
    }

    /// <summary>Registra <see cref="FileSystemRubricProvider"/> con opzioni programmatiche.</summary>
    public static IServiceCollection AddFileSystemRubrics(
        this IServiceCollection services, Action<FileSystemRubricsOptions>? configure = null)
    {
        if (configure is not null)
            services.Configure(configure);

        return RegisterProvider(services);
    }

    private static IServiceCollection RegisterProvider(IServiceCollection services)
    {
        services.AddSingleton<FileSystemRubricProvider>();
        services.AddSingleton<IRubricProvider>(sp => sp.GetRequiredService<FileSystemRubricProvider>());
        return services;
    }
}
