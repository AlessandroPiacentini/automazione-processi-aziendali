using GECO.CRM.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GECO.CRM.Infrastructure.Persistence.Configurations;

public class GuardrailStateConfiguration : IEntityTypeConfiguration<GuardrailState>
{
    public void Configure(EntityTypeBuilder<GuardrailState> builder)
    {
        builder.ToTable("GuardrailStates");
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever(); // Guid generato lato client (GuardrailState.CreateEnabled)

        builder.Property(s => s.Scope).IsRequired().HasMaxLength(100);
        builder.HasIndex(s => s.Scope).IsUnique();
    }
}
