using GECO.CRM.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GECO.CRM.Infrastructure.Persistence.Configurations;

public class AgentRunConfiguration : IEntityTypeConfiguration<AgentRun>
{
    public void Configure(EntityTypeBuilder<AgentRun> builder)
    {
        builder.ToTable("AgentRuns");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever(); // Guid generato lato client (AgentRun.Create)

        builder.Property(r => r.RunType).IsRequired().HasMaxLength(50);
        builder.Property(r => r.Role).HasConversion<string>().HasMaxLength(20);
        builder.Property(r => r.PlaybookVersion).HasMaxLength(50);
        builder.Property(r => r.TriggeredBy).IsRequired().HasMaxLength(200);
        builder.Property(r => r.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(r => r.Error).HasMaxLength(2000);
        builder.Property(r => r.SummaryText).HasMaxLength(2000);
        builder.Property(r => r.IdempotencyKey).HasMaxLength(200);

        builder.HasIndex(r => r.RunType);
        builder.HasIndex(r => r.Status);
        builder.HasIndex(r => r.VerticalId);
        // Filtrato (G12): stesso pattern di SendJob.IdempotencyKey/Azienda.PartitaIva.
        builder.HasIndex(r => r.IdempotencyKey).IsUnique().HasFilter("\"IdempotencyKey\" IS NOT NULL");
    }
}
