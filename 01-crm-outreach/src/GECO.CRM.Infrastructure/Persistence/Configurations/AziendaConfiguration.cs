using GECO.CRM.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GECO.CRM.Infrastructure.Persistence.Configurations;

public class AziendaConfiguration : IEntityTypeConfiguration<Azienda>
{
    public void Configure(EntityTypeBuilder<Azienda> builder)
    {
        builder.ToTable("Aziende");
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever(); // Guid generato lato client (Azienda.Create)

        builder.Property(a => a.Name).IsRequired().HasMaxLength(200);
        builder.Property(a => a.NameNormalized).IsRequired().HasMaxLength(200);
        builder.Property(a => a.PartitaIva).HasMaxLength(20);
        builder.Property(a => a.Website).HasMaxLength(500);
        builder.Property(a => a.EmailDomain).HasMaxLength(255);
        builder.Property(a => a.City).HasMaxLength(100);
        builder.Property(a => a.Province).HasMaxLength(10);
        builder.Property(a => a.FitReason).HasMaxLength(2000);
        builder.Property(a => a.DiscardReason).HasMaxLength(1000);
        builder.Property(a => a.SourceName).IsRequired().HasMaxLength(200);
        builder.Property(a => a.SourceUrl).HasMaxLength(1000);
        builder.Property(a => a.Status).HasConversion<string>().HasMaxLength(20);

        builder.HasIndex(a => a.NameNormalized);
        builder.HasIndex(a => a.PartitaIva).IsUnique().HasFilter("\"PartitaIva\" IS NOT NULL");
        builder.HasIndex(a => a.EmailDomain);
        builder.HasIndex(a => new { a.VerticalId, a.Status });
        builder.HasIndex(a => a.FitScore);

        builder.HasOne<Vertical>()
            .WithMany()
            .HasForeignKey(a => a.VerticalId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
