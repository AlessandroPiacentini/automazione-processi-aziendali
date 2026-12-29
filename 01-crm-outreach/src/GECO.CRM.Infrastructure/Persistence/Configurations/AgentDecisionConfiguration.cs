using GECO.CRM.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GECO.CRM.Infrastructure.Persistence.Configurations;

public class AgentDecisionConfiguration : IEntityTypeConfiguration<AgentDecision>
{
    public void Configure(EntityTypeBuilder<AgentDecision> builder)
    {
        builder.ToTable("AgentDecisions");
        builder.HasKey(d => d.Id);
        builder.Property(d => d.Id).ValueGeneratedNever(); // Guid generato lato client (AgentDecision.Create)

        builder.Property(d => d.DecisionType).HasConversion<string>().HasMaxLength(30);
        builder.Property(d => d.Target).IsRequired().HasMaxLength(200);
        builder.Property(d => d.Chosen).IsRequired().HasMaxLength(4000);
        builder.Property(d => d.Outcome).IsRequired().HasMaxLength(20);
        builder.Property(d => d.Reasoning).IsRequired();
        builder.Property(d => d.PlaybookVersion).IsRequired().HasMaxLength(50);
        builder.Property(d => d.PromptVersion).HasMaxLength(50);
        builder.Property(d => d.TemplateVersionId).HasMaxLength(100);
        builder.Property(d => d.ModelId).HasMaxLength(100);
        builder.Property(d => d.InputHash).IsRequired().HasMaxLength(64);
        builder.Property(d => d.StateBeforeHash).IsRequired().HasMaxLength(64);
        builder.Property(d => d.StateAfterHash).IsRequired().HasMaxLength(64);
        builder.Property(d => d.PrevHash).IsRequired().HasMaxLength(64);
        builder.Property(d => d.Hash).IsRequired().HasMaxLength(64);

        builder.HasIndex(d => new { d.RunId, d.SequenceNumber });
        builder.HasIndex(d => d.Target);
        builder.HasIndex(d => d.Timestamp);
        // Rete di sicurezza dell'append serializzato: un solo record può avere un dato
        // predecessore — se AppendAsync legge una PrevHash stantia (scrittura concorrente sfuggita al
        // SemaphoreSlim di processo), l'insert fallisce qui invece di corrompere la catena in silenzio.
        builder.HasIndex(d => d.PrevHash).IsUnique();

        // Restrict, non Cascade: cancellare un AgentRun (oggi non previsto da nessun metodo) non deve
        // mai poter trascinare via delle AgentDecision — sarebbe una cancellazione dell'audit trail.
        builder.HasOne<AgentRun>()
            .WithMany()
            .HasForeignKey(d => d.RunId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
