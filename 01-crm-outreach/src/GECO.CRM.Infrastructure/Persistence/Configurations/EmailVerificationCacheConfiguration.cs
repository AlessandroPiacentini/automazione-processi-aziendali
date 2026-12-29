using GECO.CRM.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GECO.CRM.Infrastructure.Persistence.Configurations;

public class EmailVerificationCacheConfiguration : IEntityTypeConfiguration<EmailVerificationCache>
{
    public void Configure(EntityTypeBuilder<EmailVerificationCache> builder)
    {
        builder.ToTable("EmailVerificationCaches");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedNever(); // Guid generato lato client (EmailVerificationCache.Create)

        builder.Property(e => e.Email).IsRequired().HasMaxLength(320); // RFC 5321
        builder.Property(e => e.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(e => e.Detail).HasMaxLength(1000);
        builder.Property(e => e.Provider).IsRequired().HasMaxLength(100);

        builder.HasIndex(e => e.Email).IsUnique();
        builder.HasIndex(e => e.CheckedAt);
    }
}
