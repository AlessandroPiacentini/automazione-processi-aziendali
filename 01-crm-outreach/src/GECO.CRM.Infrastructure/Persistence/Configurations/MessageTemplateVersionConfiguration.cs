using GECO.CRM.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GECO.CRM.Infrastructure.Persistence.Configurations;

public class MessageTemplateVersionConfiguration : IEntityTypeConfiguration<MessageTemplateVersion>
{
    public void Configure(EntityTypeBuilder<MessageTemplateVersion> builder)
    {
        builder.ToTable("MessageTemplateVersions");
        builder.HasKey(v => v.Id);
        builder.Property(v => v.Id).ValueGeneratedNever(); // Guid generato lato client (MessageTemplateVersion.Create)

        builder.Property(v => v.TemplateKey).IsRequired().HasMaxLength(200);
        builder.Property(v => v.ExperimentArm).IsRequired().HasMaxLength(50);
        builder.Property(v => v.Subject).IsRequired();
        builder.Property(v => v.HtmlBody).IsRequired();
        builder.Property(v => v.ChangeReason).IsRequired();
        builder.Property(v => v.Status).HasConversion<string>().HasMaxLength(20);

        builder.HasIndex(v => new { v.TemplateKey, v.Version }).IsUnique();
        builder.HasIndex(v => new { v.TemplateKey, v.Status });
    }
}
