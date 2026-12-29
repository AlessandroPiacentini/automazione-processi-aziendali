using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace GECO.Omni.Istruttoria.Persistenza.Migrazioni.PostgreSql;

/// <summary>Sottoclasse provider-specifica per PostgreSQL (F3.1) — vedi <see cref="IstruttoriaDbContext"/> per il perché di due tipi concreti invece di uno.</summary>
public sealed class IstruttoriaPostgreSqlDbContext(DbContextOptions<IstruttoriaPostgreSqlDbContext> options) : IstruttoriaDbContext(options);

/// <summary>
/// Factory di design-time per <c>dotnet ef migrations add -o Migrazioni/PostgreSql --context IstruttoriaPostgreSqlDbContext</c>.
/// La stringa di connessione qui è solo per generare lo schema — non è usata a runtime.
/// </summary>
public sealed class IstruttoriaPostgreSqlDbContextFactory : IDesignTimeDbContextFactory<IstruttoriaPostgreSqlDbContext>
{
    /// <inheritdoc/>
    public IstruttoriaPostgreSqlDbContext CreateDbContext(string[] args)
    {
        var builder = new DbContextOptionsBuilder<IstruttoriaPostgreSqlDbContext>();
        builder.UseNpgsql("Host=localhost;Database=design-time;Username=design-time;Password=design-time", npgsql => npgsql.MigrationsAssembly(typeof(IstruttoriaPostgreSqlDbContext).Assembly.FullName));
        return new IstruttoriaPostgreSqlDbContext(builder.Options);
    }
}
