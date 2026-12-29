using Microsoft.EntityFrameworkCore;

namespace GECO.Omni.Istruttoria.Persistenza;

/// <summary>Adatta <see cref="IDbContextFactory{TContext}"/> di un tipo concreto (SQLite o PostgreSQL) a <see cref="IIstruttoriaDbContextFactory"/>.</summary>
public sealed class IstruttoriaDbContextFactoryAdapter<TContext>(IDbContextFactory<TContext> interno) : IIstruttoriaDbContextFactory
    where TContext : IstruttoriaDbContext
{
    /// <inheritdoc/>
    public async Task<IstruttoriaDbContext> CreateDbContextAsync(CancellationToken ct = default) =>
        await interno.CreateDbContextAsync(ct);
}
