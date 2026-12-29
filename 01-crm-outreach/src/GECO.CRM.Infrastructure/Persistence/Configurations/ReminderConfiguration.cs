using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GECO.CRM.Infrastructure.Persistence.Configurations;

public class ReminderConfiguration : IEntityTypeConfiguration<Reminder>
{
    public void Configure(EntityTypeBuilder<Reminder> builder)
    {
        builder.ToTable("Reminders");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever(); // Guid generato lato client (Reminder.Create), come Activity/Contact/SendJob

        builder.Property(r => r.Text).IsRequired().HasMaxLength(2000);
        builder.Property(r => r.Status).HasConversion<string>().HasMaxLength(20);
        builder.Property(r => r.CreatedBy).IsRequired().HasMaxLength(100);

        builder.HasIndex(r => r.ContactId);
        builder.HasIndex(r => new { r.Status, r.DueDate });

        builder.HasOne<Contact>()
            .WithMany()
            .HasForeignKey(r => r.ContactId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
