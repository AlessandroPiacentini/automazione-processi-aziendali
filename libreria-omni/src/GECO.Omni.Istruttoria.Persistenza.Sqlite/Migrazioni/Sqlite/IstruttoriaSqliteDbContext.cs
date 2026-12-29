using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace GECO.Omni.Istruttoria.Persistenza.Migrazioni.Sqlite;

/// <summary>Sottoclasse provider-specifica per SQLite (F3.1) — vedi <see cref="IstruttoriaDbContext"/> per il perché di due tipi concreti invece di uno.</summary>
public sealed class IstruttoriaSqliteDbContext(DbContextOptions<IstruttoriaSqliteDbContext> options) : IstruttoriaDbContext(options);

/// <summary>
/// Factory di design-time per <c>dotnet ef migrations add -o Migrazioni/Sqlite --context IstruttoriaSqliteDbContext</c>.
/// La stringa di connessione qui è solo per generare lo schema — non è usata a runtime, dove la
/// connessione reale arriva da <c>AddIstruttoriaPersistenzaSqlite</c> tramite l'host (F3.2).
/// </summary>
public sealed class IstruttoriaSqliteDbContextFactory : IDesignTimeDbContextFactory<IstruttoriaSqliteDbContext>
{
    /// <inheritdoc/>
    public IstruttoriaSqliteDbContext CreateDbContext(string[] args)
    {
        var builder = new DbContextOptionsBuilder<IstruttoriaSqliteDbContext>();
        builder.UseSqlite("Data Source=design-time-sqlite.db", sqlite => sqlite.MigrationsAssembly(typeof(IstruttoriaSqliteDbContext).Assembly.FullName));
        return new IstruttoriaSqliteDbContext(builder.Options);
    }
}
