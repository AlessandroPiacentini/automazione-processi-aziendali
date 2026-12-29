using GECO.CRM.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GECO.CRM.Infrastructure.Persistence.Configurations;

public class PlaybookConfiguration : IEntityTypeConfiguration<Playbook>
{
    public void Configure(EntityTypeBuilder<Playbook> builder)
    {
        builder.ToTable("Playbooks");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever(); // Guid generato lato client (Playbook.Create/CreateNextVersion)

        builder.Property(p => p.ContentJson).IsRequired();
        builder.Property(p => p.ChangeReason).IsRequired().HasMaxLength(2000);
        builder.Property(p => p.VersionLabel).HasMaxLength(200);
        builder.Property(p => p.CreatedBy).IsRequired().HasMaxLength(100);

        // Una versione per verticale è unica; niente FK dichiarata su PreviousVersionId (catena
        // logica, non referenziale — stesso motivo per cui AgentDecision.PrevHash non è una FK: una
        // versione "precedente" resta leggibile anche se la si volesse spostare fra verticali in futuro).
        builder.HasIndex(p => new { p.VerticalId, p.Version }).IsUnique();
        builder.HasIndex(p => new { p.VerticalId, p.IsSuperseded });

        builder.HasOne<Vertical>()
            .WithMany()
            .HasForeignKey(p => p.VerticalId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
