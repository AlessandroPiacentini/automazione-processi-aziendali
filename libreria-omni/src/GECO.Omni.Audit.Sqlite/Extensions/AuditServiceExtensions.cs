using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GECO.Omni.Audit.Extensions;

/// <summary>Estensioni <see cref="IServiceCollection"/> per registrare l'audit log SQLite hash-chained.</summary>
public static class AuditServiceExtensions
{
    /// <summary>
    /// Registra <see cref="IAuditLog"/> (implementazione SQLite <see cref="HashChainedAuditLog"/>) come
    /// singleton — una connessione SQLite persistente per l'intera vita dell'host.
    /// </summary>
    public static IServiceCollection AddAuditLog(
        this IServiceCollection services,
        Action<AuditOptions>? configure = null)
    {
        services.TryAddSingleton(_ =>
        {
            var options = new AuditOptions();
            configure?.Invoke(options);
            return options;
        });

        services.TryAddSingleton<IAuditLog>(sp => new HashChainedAuditLog(sp.GetRequiredService<AuditOptions>()));

        return services;
    }
}
