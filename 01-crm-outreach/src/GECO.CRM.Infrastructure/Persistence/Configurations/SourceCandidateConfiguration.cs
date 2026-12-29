using GECO.CRM.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GECO.CRM.Infrastructure.Persistence.Configurations;

public class SourceCandidateConfiguration : IEntityTypeConfiguration<SourceCandidate>
{
    public void Configure(EntityTypeBuilder<SourceCandidate> builder)
    {
        builder.ToTable("SourceCandidates");
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever(); // Guid generato lato client (SourceCandidate.Create)

        builder.Property(c => c.RawName).IsRequired().HasMaxLength(500);
        builder.Property(c => c.PartitaIva).HasMaxLength(50);
        builder.Property(c => c.EmailDomain).HasMaxLength(255);
        builder.Property(c => c.SourceName).IsRequired().HasMaxLength(200);
        builder.Property(c => c.SourceUrl).HasMaxLength(2000);
        builder.Property(c => c.DedupKey).IsRequired().HasMaxLength(64);
        builder.Property(c => c.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(c => c.DiscardReason).HasMaxLength(1000);

        // Idempotenza per costruzione: rieseguire lo stesso sourcing non crea duplicati
        // — rete di sicurezza a livello DB, il controllo primario è nel servizio applicativo (check-poi-add).
        builder.HasIndex(c => c.DedupKey).IsUnique();
        builder.HasIndex(c => c.VerticalId);
        builder.HasIndex(c => c.Status);
    }
}
