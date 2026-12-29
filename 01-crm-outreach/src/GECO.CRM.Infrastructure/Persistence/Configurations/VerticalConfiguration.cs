using GECO.CRM.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GECO.CRM.Infrastructure.Persistence.Configurations;

public class VerticalConfiguration : IEntityTypeConfiguration<Vertical>
{
    public void Configure(EntityTypeBuilder<Vertical> builder)
    {
        builder.ToTable("Verticals");
        builder.HasKey(v => v.Id);
        builder.Property(v => v.Id).ValueGeneratedNever(); // Guid generato lato client (Vertical.Create), come Contact/Activity/Reminder

        builder.Property(v => v.Key).IsRequired().HasMaxLength(50);
        builder.Property(v => v.Name).IsRequired().HasMaxLength(200);
        builder.Property(v => v.PauseReason).HasMaxLength(1000);
        builder.Property(v => v.Status).HasConversion<string>().HasMaxLength(20);

        builder.HasIndex(v => v.Key).IsUnique();
    }
}
