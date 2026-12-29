using GECO.Corso.Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace GECO.Corso.Infrastructure.Persistence;

public class CorsoDbContext : IdentityDbContext<Studente, IdentityRole<Guid>, Guid>
{
    public CorsoDbContext(DbContextOptions<CorsoDbContext> options) : base(options) { }

    public DbSet<Modulo> Moduli => Set<Modulo>();
    public DbSet<AccessoModulo> AccessiModuli => Set<AccessoModulo>();
    public DbSet<Lezione> Lezioni => Set<Lezione>();
    public DbSet<Allegato> Allegati => Set<Allegato>();
    public DbSet<Avanzamento> Avanzamenti => Set<Avanzamento>();
    public DbSet<Evento> Eventi => Set<Evento>();
    public DbSet<DomandaTest> Domande => Set<DomandaTest>();
    public DbSet<ProvaTest> ProveTest => Set<ProvaTest>();
    public DbSet<Attestato> Attestati => Set<Attestato>();
    public DbSet<Pagamento> Pagamenti => Set<Pagamento>();
    public DbSet<StripeEvento> StripeEventi => Set<StripeEvento>();
    public DbSet<TentativoPagamento> TentativiPagamento => Set<TentativoPagamento>();
    public DbSet<Abbonamento> Abbonamenti => Set<Abbonamento>();
    public DbSet<Lavorazione> Lavorazioni => Set<Lavorazione>();
    public DbSet<SessioneVideo> SessioniVideo => Set<SessioneVideo>();
    public DbSet<VisioneBin> VisioniBin => Set<VisioneBin>();
    public DbSet<SaltoBin> SaltiBin => Set<SaltoBin>();
    public DbSet<ContatoreGiornaliero> Contatori => Set<ContatoreGiornaliero>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);
        b.ApplyConfigurationsFromAssembly(typeof(CorsoDbContext).Assembly);
    }
}
