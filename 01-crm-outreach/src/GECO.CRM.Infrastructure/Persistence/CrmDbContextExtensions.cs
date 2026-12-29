using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GECO.CRM.Infrastructure.Persistence;

public static class CrmDbContextExtensions
{
    /// <summary>Registra il DbContext SQLite. La stringa di connessione è tipicamente "Data Source=data/crm.db".</summary>
    public static IServiceCollection AddCrmPersistence(this IServiceCollection services, string connectionString)
    {
        EnsureSqliteDirectoryExists(connectionString);
        services.AddDbContext<CrmDbContext>(options => options.UseSqlite(connectionString));
        return services;
    }

    // SQLite non crea la cartella del file di destinazione: senza questo, un volume Docker montato
    // vuoto (o il primo avvio in locale) fallisce con "unable to open database file".
    private static void EnsureSqliteDirectoryExists(string connectionString)
    {
        var dataSource = new SqliteConnectionStringBuilder(connectionString).DataSource;
        if (string.IsNullOrWhiteSpace(dataSource) || dataSource.Equals(":memory:", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var directory = Path.GetDirectoryName(Path.GetFullPath(dataSource));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }
    }

    /// <summary>Applica le migrazioni pendenti. Da chiamare all'avvio del Web/Worker, dietro un flag configurabile.</summary>
    public static async Task MigrateCrmDatabaseAsync(this IServiceProvider serviceProvider, CancellationToken cancellationToken = default)
    {
        using var scope = serviceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<CrmDbContext>();
        await dbContext.Database.MigrateAsync(cancellationToken);
    }
}
