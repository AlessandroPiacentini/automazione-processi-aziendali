namespace GECO.Omni.Istruttoria.Persistenza;

/// <summary>
/// Indirizza verso il provider configurato (registrato dal pacchetto del provider: Persistenza.Sqlite o Persistenza.PostgreSql) restituendo sempre il
/// tipo base <see cref="IstruttoriaDbContext"/> — <see cref="PersistenzaPraticaGenericaStore"/> non deve
/// sapere se sotto c'è SQLite o PostgreSQL, solo interrogare via i <c>DbSet</c> dichiarati sulla base.
/// </summary>
public interface IIstruttoriaDbContextFactory
{
    /// <summary>Apre un nuovo contesto sul provider configurato — ogni chiamata un contesto fresco (mai condiviso fra operazioni concorrenti).</summary>
    Task<IstruttoriaDbContext> CreateDbContextAsync(CancellationToken ct = default);
}
