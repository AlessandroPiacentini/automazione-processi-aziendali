using GECO.Omni.Istruttoria.Persistenza.Migrazioni.PostgreSql;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GECO.Omni.Istruttoria.Persistenza;

/// <summary>Registrazione DI della persistenza dell'istruttoria su PostgreSql.</summary>
public static class PostgreSqlPersistenzaExtensions
{
    /// <summary>
    /// Registra il <see cref="IIstruttoriaDbContextFactory"/> su PostgreSql (<paramref name="connectionString"/>, migrazioni di questo pacchetto) e,
    /// con lo stesso passo, il nucleo (<see cref="IstruttoriaPersistenzaServiceExtensions.AddIstruttoriaPersistenzaCore"/>): store e archivio documenti.
    /// </summary>
    public static IServiceCollection AddIstruttoriaPersistenzaPostgreSql(this IServiceCollection services, string connectionString, Action<ArchivioDocumentiOptions> configuraArchivio)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.AddDbContextFactory<IstruttoriaPostgreSqlDbContext>(builder =>
            builder.UseNpgsql(connectionString, o => o.MigrationsAssembly(typeof(IstruttoriaPostgreSqlDbContext).Assembly.FullName)));
        services.TryAddScoped<IIstruttoriaDbContextFactory, IstruttoriaDbContextFactoryAdapter<IstruttoriaPostgreSqlDbContext>>();

        return services.AddIstruttoriaPersistenzaCore(configuraArchivio);
    }
}
