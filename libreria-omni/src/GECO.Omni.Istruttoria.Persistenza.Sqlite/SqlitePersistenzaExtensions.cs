using GECO.Omni.Istruttoria.Persistenza.Migrazioni.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GECO.Omni.Istruttoria.Persistenza;

/// <summary>Registrazione DI della persistenza dell'istruttoria su Sqlite.</summary>
public static class SqlitePersistenzaExtensions
{
    /// <summary>
    /// Registra il <see cref="IIstruttoriaDbContextFactory"/> su Sqlite (<paramref name="connectionString"/>, migrazioni di questo pacchetto) e,
    /// con lo stesso passo, il nucleo (<see cref="IstruttoriaPersistenzaServiceExtensions.AddIstruttoriaPersistenzaCore"/>): store e archivio documenti.
    /// </summary>
    public static IServiceCollection AddIstruttoriaPersistenzaSqlite(this IServiceCollection services, string connectionString, Action<ArchivioDocumentiOptions> configuraArchivio)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.AddDbContextFactory<IstruttoriaSqliteDbContext>(builder =>
            builder.UseSqlite(connectionString, o => o.MigrationsAssembly(typeof(IstruttoriaSqliteDbContext).Assembly.FullName)));
        services.TryAddScoped<IIstruttoriaDbContextFactory, IstruttoriaDbContextFactoryAdapter<IstruttoriaSqliteDbContext>>();

        return services.AddIstruttoriaPersistenzaCore(configuraArchivio);
    }
}
