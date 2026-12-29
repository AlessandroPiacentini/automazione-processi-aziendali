using GECO.CRM.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GECO.CRM.Infrastructure.Persistence.Configurations;

public class SequenceConfiguration : IEntityTypeConfiguration<Sequence>
{
    public void Configure(EntityTypeBuilder<Sequence> builder)
    {
        builder.ToTable("Sequences");
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever(); // Guid generato lato client (Sequence.Create)

        builder.Property(s => s.Key).IsRequired().HasMaxLength(200);
        builder.Property(s => s.Name).IsRequired().HasMaxLength(200);

        builder.HasIndex(s => s.Key).IsUnique();
        builder.HasIndex(s => s.VerticalId);

        builder.HasMany(s => s.Steps)
            .WithOne()
            .HasForeignKey(step => step.SequenceId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation(s => s.Steps).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}
