using GECO.CRM.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GECO.CRM.Infrastructure.Persistence.Configurations;

public class ForbiddenPhraseConfiguration : IEntityTypeConfiguration<ForbiddenPhrase>
{
    public void Configure(EntityTypeBuilder<ForbiddenPhrase> builder)
    {
        builder.ToTable("ForbiddenPhrases");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever(); // Guid generato lato client (ForbiddenPhrase.Create)

        builder.Property(p => p.Phrase).IsRequired().HasMaxLength(500);
        builder.Property(p => p.Reason).IsRequired().HasMaxLength(1000);
        builder.Property(p => p.AddedBy).IsRequired().HasMaxLength(200);
        builder.Property(p => p.DeactivatedBy).HasMaxLength(200);
        builder.Property(p => p.DeactivationReason).HasMaxLength(1000);

        builder.HasIndex(p => p.VerticalId);
        builder.HasIndex(p => p.IsActive);
    }
}
