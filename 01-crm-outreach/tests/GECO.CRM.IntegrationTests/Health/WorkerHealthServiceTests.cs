using GECO.CRM.Domain.Entities;
using GECO.CRM.Infrastructure.Health;
using GECO.CRM.Infrastructure.Persistence;
using GECO.CRM.Infrastructure.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace GECO.CRM.IntegrationTests.Health;

public class WorkerHealthServiceTests : IAsyncLifetime
{
    private SqliteConnection _connection = null!;
    private CrmDbContext _dbContext = null!;
    private WorkerHeartbeatRepository _repository = null!;
    private UnitOfWork _unitOfWork = null!;
    private HeartbeatService _heartbeatService = null!;
    private WorkerHealthService _healthService = null!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync();

        var options = new DbContextOptionsBuilder<CrmDbContext>().UseSqlite(_connection).Options;
        _dbContext = new CrmDbContext(options);
        await _dbContext.Database.MigrateAsync();

        _repository = new WorkerHeartbeatRepository(_dbContext);
        _unitOfWork = new UnitOfWork(_dbContext);
        _heartbeatService = new HeartbeatService(_repository, _unitOfWork);
        _healthService = new WorkerHealthService(_repository);
    }

    public async Task DisposeAsync()
    {
        await _dbContext.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task RecentBeat_IsHealthy()
    {
        await _heartbeatService.RecordBeatAsync("OutboundMailWorker", "instance-1", "Ok", "3 inviate", 300, "1.0");

        var health = await _healthService.GetHealthAsync();

        var status = Assert.Single(health);
        Assert.True(status.IsHealthy);
        Assert.True(status.Age < TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task OldBeat_IsUnhealthy_WithExactAge()
    {
        // Simula un battito vecchio scrivendo direttamente l'entità con LastBeatAt nel passato:
        // HeartbeatService.RecordBeatAsync scrive sempre DateTime.UtcNow, non è utilizzabile per questo scenario.
        var staleHeartbeat = WorkerHeartbeat.Create("InboundMailWorker", "instance-1", "Ok", "ok", 300, "1.0");
        await _repository.AddAsync(staleHeartbeat);
        await _unitOfWork.SaveChangesAsync();

        _dbContext.ChangeTracker.Clear();
        var raw = await _dbContext.WorkerHeartbeats.FirstAsync(h => h.WorkerName == "InboundMailWorker");
        // TickIntervalSeconds=300 → sano fino a 900s di età; 1000s la rende sicuramente non sana.
        var staleAt = DateTime.UtcNow.AddSeconds(-1000);
        await _dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE WorkerHeartbeats SET LastBeatAt = {staleAt} WHERE Id = {raw.Id}");

        var health = await _healthService.GetHealthAsync();

        var status = Assert.Single(health);
        Assert.False(status.IsHealthy);
        Assert.InRange(status.Age.TotalSeconds, 999, 1010);
    }

    [Fact]
    public async Task RecordBeatAsync_CalledTwice_UpsertsSameRow_NoDuplicate()
    {
        await _heartbeatService.RecordBeatAsync("PredictionResolverWorker", "instance-1", "Ok", "primo giro", 21600, "1.0");
        await _heartbeatService.RecordBeatAsync("PredictionResolverWorker", "instance-1", "Ok", "secondo giro", 21600, "1.0");

        var health = await _healthService.GetHealthAsync();

        var status = Assert.Single(health);
        Assert.Equal("secondo giro", status.LastTickSummary);
    }

    [Fact]
    public async Task GetHealthAsync_NoHeartbeatsEver_ReturnsEmpty()
    {
        var health = await _healthService.GetHealthAsync();

        Assert.Empty(health);
    }
}
