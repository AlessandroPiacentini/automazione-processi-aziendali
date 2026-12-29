using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GECO.Omni.Istruttoria.Persistenza;

/// <summary>
/// Composition root del nucleo di <c>GECO.Omni.Istruttoria.Persistenza</c> (F3.1). Il nucleo non conosce il motore di database:
/// lo store e l'archivio dei documenti si registrano qui, il <see cref="IIstruttoriaDbContextFactory"/> lo registra il pacchetto
/// del provider (<c>AddIstruttoriaPersistenzaSqlite</c> in <c>Persistenza.Sqlite</c>, <c>AddIstruttoriaPersistenzaPostgreSql</c> in
/// <c>Persistenza.PostgreSql</c>). L'host applica le migrazioni separatamente: la composition root registra i servizi, non
/// esegue effetti collaterali sul database all'avvio.
/// </summary>
public static class IstruttoriaPersistenzaServiceExtensions
{
    /// <summary>Registra <see cref="IPraticaGenericaStore"/> (EF Core) e <see cref="IArchivioDocumenti"/> (filesystem). Richiede un provider di database.</summary>
    public static IServiceCollection AddIstruttoriaPersistenzaCore(this IServiceCollection services, Action<ArchivioDocumentiOptions> configuraArchivio)
    {
        ArgumentNullException.ThrowIfNull(configuraArchivio);

        services.TryAddScoped<IPraticaGenericaStore, PersistenzaPraticaGenericaStore>();
        services.Configure(configuraArchivio);
        services.TryAddSingleton<IArchivioDocumenti, FileSystemArchivioDocumenti>();
        return services;
    }
}
