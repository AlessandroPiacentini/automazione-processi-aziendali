using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GECO.Corso.Infrastructure.Persistence;

public static class CorsoPersistenceExtensions
{
    public static IServiceCollection AddCorsoPersistence(this IServiceCollection services, string connectionString)
    {
        EnsureDatabaseFolder(connectionString);
        services.AddDbContext<CorsoDbContext>(o => o.UseSqlite(connectionString));
        return services;
    }

    /// <summary>Applica le migration e attiva WAL (letture e scritture dei ping di avanzamento non si bloccano).</summary>
    public static async Task MigrateCorsoDatabaseAsync(this IServiceProvider sp, CancellationToken ct = default)
    {
        await using var scope = sp.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CorsoDbContext>();
        await db.Database.MigrateAsync(ct);
        if (db.Database.IsSqlite() && !IsInMemory(db.Database.GetConnectionString()))
            await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", ct);
    }

    private static bool IsInMemory(string? cs) => cs is null || cs.Contains(":memory:", StringComparison.OrdinalIgnoreCase);

    private static void EnsureDatabaseFolder(string connectionString)
    {
        if (IsInMemory(connectionString)) return;
        var path = new SqliteConnectionStringBuilder(connectionString).DataSource;
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
    }
}
