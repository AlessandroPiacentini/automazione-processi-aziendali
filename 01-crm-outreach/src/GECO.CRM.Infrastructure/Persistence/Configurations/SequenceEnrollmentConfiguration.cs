using GECO.CRM.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GECO.CRM.Infrastructure.Persistence.Configurations;

public class SequenceEnrollmentConfiguration : IEntityTypeConfiguration<SequenceEnrollment>
{
    public void Configure(EntityTypeBuilder<SequenceEnrollment> builder)
    {
        builder.ToTable("SequenceEnrollments");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedNever(); // Guid generato lato client (SequenceEnrollment.Create)

        builder.Property(e => e.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(e => e.StopReason).HasMaxLength(200);

        builder.HasIndex(e => e.SequenceId);
        builder.HasIndex(e => e.NextStepDueAt);

        // Vincolo forte: al più una iscrizione Attiva per contatto — indice univoco
        // filtrato solo sulle righe Attiva, non su tutta la tabella (un contatto può avere molte
        // iscrizioni Interrotta/Completata nel tempo, solo mai più di una Attiva insieme).
        builder.HasIndex(e => e.ContactId)
            .IsUnique()
            .HasFilter("\"Status\" = 'Attiva'");
    }
}
