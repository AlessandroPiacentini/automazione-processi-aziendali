using GECO.CRM.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GECO.CRM.Infrastructure.Persistence.Configurations;

public class ActivityConfiguration : IEntityTypeConfiguration<Activity>
{
    public void Configure(EntityTypeBuilder<Activity> builder)
    {
        builder.ToTable("Activities");
        builder.HasKey(a => a.Id);
        // Guid generato lato client (Activity.Create), mai da EF/DB: senza questo, un'Activity
        // aggiunta alla collezione di un Contact GIA' tracciato (non appena creato/Add()-ato) viene
        // scambiata per un'entità esistente e genera un UPDATE invece di un INSERT (0 righe toccate
        // → DbUpdateConcurrencyException) — capitato per davvero nel Worker.
        builder.Property(a => a.Id).ValueGeneratedNever();

        builder.Property(a => a.Type).HasConversion<string>().HasMaxLength(30);
        builder.Property(a => a.Channel).HasConversion<string>().HasMaxLength(20);
        builder.Property(a => a.Actor).HasConversion<string>().HasMaxLength(20);
        builder.Property(a => a.Text).HasMaxLength(4000);

        builder.Property(a => a.Outcome).HasConversion<string>().HasMaxLength(20);
        builder.Property(a => a.TemplateKey).HasMaxLength(100);
        builder.Property(a => a.CallEsito).HasConversion<string>().HasMaxLength(20);
        builder.Property(a => a.BounceType).HasConversion<string>().HasMaxLength(10);
        builder.Property(a => a.PlaybookVersion).HasMaxLength(50);
        builder.Property(a => a.TemplateVersionId).HasMaxLength(100);

        builder.HasIndex(a => a.ContactId);
        builder.HasIndex(a => a.Timestamp);
        builder.HasIndex(a => a.DecisionId);
        builder.HasIndex(a => a.MessageTemplateVersionId);

        // SetNull, non Restrict/Cascade: AgentDecision non si cancella mai (append-only), quindi in
        // pratica non scatta — ma se mai succedesse, un'Activity storica non deve bloccarsi né sparire
        // solo perché il collegamento al ragionamento non c'è più.
        builder.HasOne<AgentDecision>()
            .WithMany()
            .HasForeignKey(a => a.DecisionId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
