using GECO.CRM.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GECO.CRM.Infrastructure.Persistence.Configurations;

public class ContactConfiguration : IEntityTypeConfiguration<Contact>
{
    public void Configure(EntityTypeBuilder<Contact> builder)
    {
        builder.ToTable("Contacts");
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever(); // Guid generato lato client (Contact.Create)

        builder.Property(c => c.Company).HasMaxLength(200);
        builder.Property(c => c.FullName).IsRequired().HasMaxLength(200);
        builder.Property(c => c.Role).HasMaxLength(200);
        builder.Property(c => c.Email).HasMaxLength(320);
        builder.Property(c => c.Phone).HasMaxLength(50);
        builder.Property(c => c.Segment).HasMaxLength(100);
        builder.Property(c => c.LinkedInUrl).HasMaxLength(500);
        builder.Property(c => c.Owner).IsRequired().HasMaxLength(100);
        builder.Property(c => c.TemplateKey).HasMaxLength(100);
        builder.Property(c => c.TemplateVariant).HasMaxLength(20);
        builder.Property(c => c.DmText).HasMaxLength(4000);

        builder.Property(c => c.EmailStatus).HasConversion<string>().HasMaxLength(20);
        builder.Property(c => c.EmailSource).HasConversion<string>().HasMaxLength(30);
        builder.Property(c => c.Source).HasConversion<string>().HasMaxLength(20);
        builder.Property(c => c.Stage).HasConversion<string>().HasMaxLength(20);
        builder.Property(c => c.LinkedInStatus).HasConversion<string>().HasMaxLength(20);

        builder.HasIndex(c => c.Email);
        builder.HasIndex(c => c.Company);
        builder.HasIndex(c => c.Stage);
        builder.HasIndex(c => c.EmailStatus);
        builder.HasIndex(c => c.AziendaId);
        builder.HasIndex(c => c.VerticalId);

        builder.HasMany(c => c.Activities)
            .WithOne()
            .HasForeignKey(a => a.ContactId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation(c => c.Activities).UsePropertyAccessMode(PropertyAccessMode.Field);

        // Cancellare un'azienda non deve cancellare le persone; i verticali non si
        // cancellano mai nel modello attuale (solo Archiviato), SetNull è la stessa scelta prudente.
        builder.HasOne<Azienda>()
            .WithMany()
            .HasForeignKey(c => c.AziendaId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne<Vertical>()
            .WithMany()
            .HasForeignKey(c => c.VerticalId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
