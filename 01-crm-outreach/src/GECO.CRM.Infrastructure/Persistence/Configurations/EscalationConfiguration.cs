using GECO.CRM.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GECO.CRM.Infrastructure.Persistence.Configurations;

public class EscalationConfiguration : IEntityTypeConfiguration<Escalation>
{
    public void Configure(EntityTypeBuilder<Escalation> builder)
    {
        builder.ToTable("Escalations");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedNever(); // Guid generato lato client (Escalation.Create)

        builder.Property(e => e.Type).HasConversion<string>().HasMaxLength(30);
        builder.Property(e => e.Severity).HasConversion<string>().HasMaxLength(20);
        builder.Property(e => e.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(e => e.Question).IsRequired();
        builder.Property(e => e.Context).IsRequired();
        builder.Property(e => e.RecommendedAction).IsRequired();

        builder.HasIndex(e => e.Status);
        builder.HasIndex(e => e.Severity);

        // RunId/DecisionId → FK verso entità append-only (mai cancellate): sicuro vincolarle Restrict.
        // ContactId/VerticalId restano scalari senza FK, di proposito: Contact è cancellabile
        // (outreach_delete_contact) — un'escalation
        // storica non deve poter bloccare né essere cancellata a cascata da quell'operazione.
        builder.HasOne<AgentRun>().WithMany().HasForeignKey(e => e.RunId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<AgentDecision>().WithMany().HasForeignKey(e => e.DecisionId).OnDelete(DeleteBehavior.Restrict);
    }
}
