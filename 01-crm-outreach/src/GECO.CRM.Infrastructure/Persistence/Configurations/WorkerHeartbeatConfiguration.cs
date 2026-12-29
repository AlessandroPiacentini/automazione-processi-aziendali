using GECO.CRM.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GECO.CRM.Infrastructure.Persistence.Configurations;

public class WorkerHeartbeatConfiguration : IEntityTypeConfiguration<WorkerHeartbeat>
{
    public void Configure(EntityTypeBuilder<WorkerHeartbeat> builder)
    {
        builder.ToTable("WorkerHeartbeats");
        builder.HasKey(h => h.Id);
        builder.Property(h => h.Id).ValueGeneratedNever(); // Guid generato lato client (WorkerHeartbeat.Create)

        builder.Property(h => h.WorkerName).IsRequired().HasMaxLength(200);
        builder.Property(h => h.InstanceId).IsRequired().HasMaxLength(200);
        builder.Property(h => h.Status).IsRequired().HasMaxLength(50);
        builder.Property(h => h.LastTickSummary).HasMaxLength(1000);
        builder.Property(h => h.Version).IsRequired().HasMaxLength(50);

        builder.HasIndex(h => h.WorkerName).IsUnique(); // una riga per worker, aggiornata in place a ogni tick
    }
}
