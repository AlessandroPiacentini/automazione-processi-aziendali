using GECO.CRM.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GECO.CRM.Infrastructure.Persistence.Configurations;

public class SequenceStepConfiguration : IEntityTypeConfiguration<SequenceStep>
{
    public void Configure(EntityTypeBuilder<SequenceStep> builder)
    {
        builder.ToTable("SequenceSteps");
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever(); // Guid generato lato client (SequenceStep.Create, via Sequence.AddStep)

        builder.Property(s => s.TemplateKey).IsRequired().HasMaxLength(200);
        builder.Property(s => s.Channel).HasConversion<string>().HasMaxLength(30);
        builder.Property(s => s.Condition).HasConversion<string>().HasMaxLength(30);

        builder.HasIndex(s => new { s.SequenceId, s.Order }).IsUnique();
    }
}
