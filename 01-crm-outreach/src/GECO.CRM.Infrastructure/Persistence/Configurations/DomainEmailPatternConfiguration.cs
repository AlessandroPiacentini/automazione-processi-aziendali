using GECO.CRM.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GECO.CRM.Infrastructure.Persistence.Configurations;

public class DomainEmailPatternConfiguration : IEntityTypeConfiguration<DomainEmailPattern>
{
    public void Configure(EntityTypeBuilder<DomainEmailPattern> builder)
    {
        builder.ToTable("DomainEmailPatterns");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever(); // Guid generato lato client (DomainEmailPattern.Create)

        builder.Property(p => p.Domain).IsRequired().HasMaxLength(255);
        builder.Property(p => p.Pattern).HasConversion<string>().HasMaxLength(30);

        builder.HasIndex(p => p.Domain).IsUnique(); // una riga per dominio, aggiornata in place
    }
}
