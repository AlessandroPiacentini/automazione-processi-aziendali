using GECO.CRM.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GECO.CRM.Infrastructure.Persistence.Configurations;

public class DossierConfiguration : IEntityTypeConfiguration<Dossier>
{
    public void Configure(EntityTypeBuilder<Dossier> builder)
    {
        builder.ToTable("Dossiers");
        builder.HasKey(d => d.Id);
        builder.Property(d => d.Id).ValueGeneratedNever(); // Guid generato lato client (Dossier.Create/CreateNextVersion)

        builder.Property(d => d.Depth).HasConversion<string>().HasMaxLength(20);
        builder.Property(d => d.ContentJson).IsRequired();
        builder.Property(d => d.SourcesJson).IsRequired();

        builder.HasIndex(d => new { d.AziendaId, d.ContactId });
        builder.HasIndex(d => d.ExpiresAt);
    }
}
