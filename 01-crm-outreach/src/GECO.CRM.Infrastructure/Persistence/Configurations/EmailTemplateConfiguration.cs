using GECO.CRM.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GECO.CRM.Infrastructure.Persistence.Configurations;

public class EmailTemplateConfiguration : IEntityTypeConfiguration<EmailTemplate>
{
    public void Configure(EntityTypeBuilder<EmailTemplate> builder)
    {
        builder.ToTable("EmailTemplates");
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever(); // Guid generato lato client (EmailTemplate.Create)

        builder.Property(t => t.Key).IsRequired().HasMaxLength(100);
        builder.Property(t => t.Subject).IsRequired().HasMaxLength(300);
        builder.Property(t => t.HtmlBody).IsRequired();
        builder.Property(t => t.Segment).HasMaxLength(100);
        builder.Property(t => t.Variant).HasConversion<string>().HasMaxLength(20);

        builder.HasIndex(t => t.Key).IsUnique();
    }
}
