using GECO.CRM.Domain.Enums;
using GECO.CRM.Infrastructure.Persistence;
using GECO.CRM.Infrastructure.Repositories;
using GECO.CRM.Infrastructure.Seeding;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace GECO.CRM.IntegrationTests.Seeding;

public class SequenceSeedServiceTests : IAsyncLifetime
{
    private SqliteConnection _connection = null!;
    private CrmDbContext _dbContext = null!;
    private SequenceSeedService _service = null!;
    private VerticalSeedService _verticalSeedService = null!;
    private SequenceRepository _sequenceRepository = null!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync();

        var options = new DbContextOptionsBuilder<CrmDbContext>().UseSqlite(_connection).Options;
        _dbContext = new CrmDbContext(options);
        await _dbContext.Database.MigrateAsync();

        var verticalRepository = new VerticalRepository(_dbContext);
        var playbookRepository = new PlaybookRepository(_dbContext);
        var unitOfWork = new UnitOfWork(_dbContext);
        _sequenceRepository = new SequenceRepository(_dbContext);
        _verticalSeedService = new VerticalSeedService(verticalRepository, playbookRepository, unitOfWork, NullLogger<VerticalSeedService>.Instance);
        _service = new SequenceSeedService(verticalRepository, _sequenceRepository, unitOfWork, NullLogger<SequenceSeedService>.Instance);
    }

    public async Task DisposeAsync()
    {
        await _dbContext.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task SeedCqsStandardAsync_WithoutVertical_Throws()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.SeedCqsStandardAsync());
    }

    [Fact]
    public async Task SeedCqsStandardAsync_CreatesActiveSequenceWithThreeSteps()
    {
        await _verticalSeedService.SeedCqsAsync();

        var result = await _service.SeedCqsStandardAsync();

        Assert.True(result.Created);
        var sequence = await _sequenceRepository.GetByKeyAsync("cqs-standard");
        Assert.NotNull(sequence);
        Assert.True(sequence!.IsActive);
        Assert.Equal(3, sequence.Steps.Count);
        Assert.Contains(sequence.Steps, s => s.Order == 1 && s.DelayDays == 0 && s.TemplateKey == "cqs-vertici" && s.Condition == StepCondition.Sempre);
        Assert.Contains(sequence.Steps, s => s.Order == 2 && s.DelayDays == 4 && s.Condition == StepCondition.NoReply);
        Assert.Contains(sequence.Steps, s => s.Order == 3 && s.DelayDays == 11 && s.Condition == StepCondition.NoReply);
    }

    [Fact]
    public async Task SeedCqsStandardAsync_RunTwice_LeavesDatabaseUnchanged()
    {
        await _verticalSeedService.SeedCqsAsync();
        await _service.SeedCqsStandardAsync();
        var afterFirst = await _sequenceRepository.ListAsync();

        var second = await _service.SeedCqsStandardAsync();
        var afterSecond = await _sequenceRepository.ListAsync();

        Assert.False(second.Created);
        Assert.Single(afterFirst);
        Assert.Single(afterSecond);
        Assert.Equal(afterFirst[0].Id, afterSecond[0].Id);
    }
}
