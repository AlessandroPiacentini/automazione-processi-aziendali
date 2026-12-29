using GECO.CRM.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GECO.CRM.Infrastructure.Persistence.Configurations;

public class PredictionConfiguration : IEntityTypeConfiguration<Prediction>
{
    public void Configure(EntityTypeBuilder<Prediction> builder)
    {
        builder.ToTable("Predictions");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever(); // Guid generato lato client (Prediction.Create)

        builder.Property(p => p.PredictionType).HasConversion<string>().HasMaxLength(30);
        builder.Property(p => p.PredictedOutcome).HasMaxLength(200);

        builder.HasIndex(p => p.DecisionId);
        builder.HasIndex(p => new { p.HorizonAt, p.ActualOutcome });
        builder.HasIndex(p => new { p.PredictionType, p.ResolvedAt });

        // Restrict come per AgentDecisions→Activities/SendJobs: AgentDecision non si cancella
        // mai, ma se mai succedesse una predizione orfana non deve sparire in silenzio.
        builder.HasOne<AgentDecision>()
            .WithMany()
            .HasForeignKey(p => p.DecisionId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
