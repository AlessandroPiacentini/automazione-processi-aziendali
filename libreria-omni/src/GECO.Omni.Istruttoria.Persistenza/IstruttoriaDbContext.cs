using GECO.Omni.Istruttoria.Persistenza.Modello;
using Microsoft.EntityFrameworkCore;

namespace GECO.Omni.Istruttoria.Persistenza;

/// <summary>
/// Il modello EF Core del motore di istruttoria (ADR-04, 04-architettura-prodotto.md §6) — una sola
/// definizione di schema, due sottoclassi concrete (<c>IstruttoriaSqliteDbContext</c>,
/// <c>IstruttoriaPostgreSqlDbContext</c>). Astratta e non registrata direttamente: EF Core scarta le
/// migrazioni di due provider per lo stesso tipo di contesto nello stesso assembly ("more than one
/// model snapshot was found") — due tipi concreti distinti, uno per provider, è il modo documentato per
/// avere migrazioni indipendenti sullo stesso modello logico.
/// </summary>
public abstract class IstruttoriaDbContext(DbContextOptions options) : DbContext(options)
{
    /// <summary>Tabella <c>pratiche</c> (§6).</summary>
    public DbSet<PraticaEntity> Pratiche => Set<PraticaEntity>();

    /// <summary>Tabella <c>documenti</c> (§6).</summary>
    public DbSet<DocumentoEntity> Documenti => Set<DocumentoEntity>();

    /// <summary>Tabella <c>esecuzioni</c> (§6).</summary>
    public DbSet<EsecuzioneEntity> Esecuzioni => Set<EsecuzioneEntity>();

    /// <summary>Tabella <c>campi_estratti</c> (§6).</summary>
    public DbSet<CampoEstrattoEntity> CampiEstratti => Set<CampoEstrattoEntity>();

    /// <summary>Tabella <c>correzioni</c> (§6, ADR-05).</summary>
    public DbSet<CorrezioneEntity> Correzioni => Set<CorrezioneEntity>();

    /// <summary>Tabella <c>esiti_controlli</c> (§6).</summary>
    public DbSet<EsitoControlloEntity> EsitiControlli => Set<EsitoControlloEntity>();

    /// <summary>Tabella <c>esiti_passi</c> (§6).</summary>
    public DbSet<EsitoPassoEntity> EsitiPassi => Set<EsitoPassoEntity>();

    /// <summary>Tabella <c>esiti_calcoli</c> (§6).</summary>
    public DbSet<EsitoCalcoloEntity> EsitiCalcoli => Set<EsitoCalcoloEntity>();

    /// <summary>Tabella <c>esiti_pratica</c> (§6).</summary>
    public DbSet<EsitoPraticaEntity> EsitiPratica => Set<EsitoPraticaEntity>();

    /// <summary>Tabella <c>decisioni</c> (§6).</summary>
    public DbSet<DecisioneEntity> Decisioni => Set<DecisioneEntity>();

    /// <summary>Configura mapping, chiavi, indici e il token di concorrenza ottimistica (§6, ADR-04) — comune a entrambi i provider.</summary>
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<PraticaEntity>(e =>
        {
            e.ToTable("pratiche");
            e.HasKey(p => p.Id);
            e.Property(p => p.Id).HasMaxLength(64);
            e.HasIndex(p => new { p.TenantId, p.Id }); // ogni lettura filtra sempre per tenant
            e.HasIndex(p => p.RiferimentoEsterno);
            // Concorrenza ottimistica (ADR-04, "due aggiornamenti simultanei della stessa pratica, uno
            // fallisce con conflitto"): un intero incrementato in applicazione, non un rowversion nativo
            // — SQLite/PostgreSQL non ne hanno uno equivalente a quello di SQL Server, e questo
            // meccanismo funziona identico su entrambi i provider (D-05: SQL Server arriva in F4.8, lo
            // stesso token varrà anche lì).
            e.Property(p => p.VersioneRiga).IsConcurrencyToken();
            e.HasMany(p => p.Documenti).WithOne(d => d.Pratica).HasForeignKey(d => d.PraticaId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(p => p.Esecuzioni).WithOne(x => x.Pratica).HasForeignKey(x => x.PraticaId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(p => p.Correzioni).WithOne(c => c.Pratica).HasForeignKey(c => c.PraticaId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(p => p.Decisioni).WithOne(d => d.Pratica).HasForeignKey(d => d.PraticaId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<DocumentoEntity>(e =>
        {
            e.ToTable("documenti");
            e.HasKey(d => d.Id);
            e.Property(d => d.Id).HasMaxLength(64);
            e.HasIndex(d => new { d.PraticaId, d.Id }); // chiave a due (pratica, documento) usata da IArchivioDocumenti/IPraticaGenericaStore (F2.9)
            e.Property(d => d.ClassificazioneConfidenza).HasPrecision(5, 4);
        });

        modelBuilder.Entity<EsecuzioneEntity>(e =>
        {
            e.ToTable("esecuzioni");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.HasIndex(x => new { x.PraticaId, x.Numero }).IsUnique();
            e.Property(x => x.CostoStimato).HasPrecision(12, 6);
        });

        modelBuilder.Entity<CampoEstrattoEntity>(e =>
        {
            e.ToTable("campi_estratti");
            e.HasKey(c => c.Id);
            e.Property(c => c.Id).ValueGeneratedOnAdd();
            e.HasIndex(c => new { c.EsecuzioneId, c.DocumentoId, c.Nome });
            e.Property(c => c.Confidenza).HasPrecision(5, 4);
            e.Property(c => c.X).HasPrecision(10, 4);
            e.Property(c => c.Y).HasPrecision(10, 4);
            e.Property(c => c.W).HasPrecision(10, 4);
            e.Property(c => c.H).HasPrecision(10, 4);
            e.HasOne(c => c.Esecuzione).WithMany(x => x.CampiEstratti).HasForeignKey(c => c.EsecuzioneId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<CorrezioneEntity>(e =>
        {
            e.ToTable("correzioni");
            e.HasKey(c => c.Id);
            e.Property(c => c.Id).ValueGeneratedOnAdd();
            e.HasIndex(c => new { c.PraticaId, c.NomeCampo });
        });

        modelBuilder.Entity<EsitoControlloEntity>(e =>
        {
            e.ToTable("esiti_controlli");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedOnAdd();
            e.HasIndex(x => new { x.EsecuzioneId, x.ConfrontoId });
            e.HasOne(x => x.Esecuzione).WithMany(x => x.EsitiControlli).HasForeignKey(x => x.EsecuzioneId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<EsitoPassoEntity>(e =>
        {
            e.ToTable("esiti_passi");
            e.HasKey(x => new { x.EsecuzioneId, x.Passo });
            e.HasOne(x => x.Esecuzione).WithMany(x => x.EsitiPassi).HasForeignKey(x => x.EsecuzioneId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<EsitoCalcoloEntity>(e =>
        {
            e.ToTable("esiti_calcoli");
            e.HasKey(x => new { x.EsecuzioneId, x.CalcoloId });
            e.HasOne(x => x.Esecuzione).WithMany(x => x.EsitiCalcoli).HasForeignKey(x => x.EsecuzioneId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<EsitoPraticaEntity>(e =>
        {
            e.ToTable("esiti_pratica");
            e.HasKey(x => x.EsecuzioneId);
            e.HasOne(x => x.Esecuzione).WithOne(x => x.EsitoPratica).HasForeignKey<EsitoPraticaEntity>(x => x.EsecuzioneId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<DecisioneEntity>(e =>
        {
            e.ToTable("decisioni");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasMaxLength(64);
            e.HasIndex(x => x.PraticaId);
        });
    }
}
