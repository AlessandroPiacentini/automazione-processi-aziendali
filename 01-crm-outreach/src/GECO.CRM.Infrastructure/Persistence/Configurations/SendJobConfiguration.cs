using GECO.CRM.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GECO.CRM.Infrastructure.Persistence.Configurations;

public class SendJobConfiguration : IEntityTypeConfiguration<SendJob>
{
    public void Configure(EntityTypeBuilder<SendJob> builder)
    {
        builder.ToTable("SendJobs");
        builder.HasKey(j => j.Id);
        builder.Property(j => j.Id).ValueGeneratedNever(); // Guid generato lato client (SendJob.Create)

        builder.Property(j => j.TemplateKey).IsRequired().HasMaxLength(100);
        builder.Property(j => j.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(j => j.Error).HasMaxLength(2000);
        builder.Property(j => j.LastBlockedBy).HasMaxLength(50);
        builder.Property(j => j.IdempotencyKey).HasMaxLength(200);

        builder.HasIndex(j => j.ContactId);
        builder.HasIndex(j => j.Status);
        builder.HasIndex(j => j.DecisionId);
        // Filtrato (G12): IdempotencyKey è nullable, molti job (UI, retry) non ne hanno una —
        // solo i valori non-null devono essere unici. Stesso pattern di Azienda.PartitaIva.
        builder.HasIndex(j => j.IdempotencyKey).IsUnique().HasFilter("\"IdempotencyKey\" IS NOT NULL");

        builder.HasOne<AgentDecision>()
            .WithMany()
            .HasForeignKey(j => j.DecisionId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
