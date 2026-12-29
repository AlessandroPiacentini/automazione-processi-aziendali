using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Infrastructure.Health;
using GECO.CRM.Infrastructure.Persistence;
using GECO.CRM.Infrastructure.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace GECO.CRM.IntegrationTests.Health;

public class StuckRunReconciliationServiceTests : IAsyncLifetime
{
    private SqliteConnection _connection = null!;
    private CrmDbContext _dbContext = null!;
    private AgentRunRepository _repository = null!;
    private UnitOfWork _unitOfWork = null!;
    private StuckRunReconciliationService _service = null!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync();

        var options = new DbContextOptionsBuilder<CrmDbContext>().UseSqlite(_connection).Options;
        _dbContext = new CrmDbContext(options);
        await _dbContext.Database.MigrateAsync();

        _repository = new AgentRunRepository(_dbContext);
        _unitOfWork = new UnitOfWork(_dbContext);
        _service = new StuckRunReconciliationService(_repository, _unitOfWork);
    }

    public async Task DisposeAsync()
    {
        await _dbContext.DisposeAsync();
        await _connection.DisposeAsync();
    }

    private async Task<Guid> SeedRunAsync(TimeSpan age, RunStatus status = RunStatus.InCorso)
    {
        var run = AgentRun.Create("Outreach", AgentRole.Writer, "manual:test");
        await _repository.AddAsync(run);
        await _unitOfWork.SaveChangesAsync();

        var startedAt = DateTime.UtcNow - age;
        await _dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE AgentRuns SET StartedAt = {startedAt}, Status = {status.ToString()} WHERE Id = {run.Id}");
        _dbContext.ChangeTracker.Clear();

        return run.Id;
    }

    [Fact]
    public async Task RunOlderThan2Hours_StillInCorso_MarkedInterrotto()
    {
        var runId = await SeedRunAsync(TimeSpan.FromHours(3));

        var count = await _service.RunAsync();

        Assert.Equal(1, count);
        var reloaded = await _repository.GetByIdAsync(runId);
        Assert.Equal(RunStatus.Interrotto, reloaded!.Status);
    }

    [Fact]
    public async Task RunYoungerThan2Hours_StillInCorso_NotTouched()
    {
        var runId = await SeedRunAsync(TimeSpan.FromMinutes(30));

        var count = await _service.RunAsync();

        Assert.Equal(0, count);
        var reloaded = await _repository.GetByIdAsync(runId);
        Assert.Equal(RunStatus.InCorso, reloaded!.Status);
    }

    [Fact]
    public async Task RunOlderThan2Hours_AlreadyCompletato_NotTouched()
    {
        var runId = await SeedRunAsync(TimeSpan.FromHours(3), RunStatus.Completato);

        var count = await _service.RunAsync();

        Assert.Equal(0, count);
        var reloaded = await _repository.GetByIdAsync(runId);
        Assert.Equal(RunStatus.Completato, reloaded!.Status);
    }
}
