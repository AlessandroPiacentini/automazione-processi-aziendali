using GECO.CRM.Domain.Enums;
using GECO.CRM.Infrastructure.Persistence;
using GECO.CRM.Infrastructure.Repositories;
using GECO.CRM.Infrastructure.Seeding;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace GECO.CRM.IntegrationTests.Seeding;

public class VerticalSeedServiceTests : IAsyncLifetime
{
    private SqliteConnection _connection = null!;
    private CrmDbContext _dbContext = null!;
    private VerticalSeedService _service = null!;
    private VerticalRepository _verticalRepository = null!;
    private PlaybookRepository _playbookRepository = null!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync();

        var options = new DbContextOptionsBuilder<CrmDbContext>().UseSqlite(_connection).Options;
        _dbContext = new CrmDbContext(options);
        await _dbContext.Database.MigrateAsync();
        _verticalRepository = new VerticalRepository(_dbContext);
        _playbookRepository = new PlaybookRepository(_dbContext);
        _service = new VerticalSeedService(_verticalRepository, _playbookRepository, new UnitOfWork(_dbContext), NullLogger<VerticalSeedService>.Instance);
    }

    public async Task DisposeAsync()
    {
        await _dbContext.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task SeedCqsAsync_CreatesActiveVerticalWithPlaybookV1()
    {
        var result = await _service.SeedCqsAsync();

        Assert.True(result.Created);
        var vertical = await _verticalRepository.GetByKeyAsync("cqs");
        Assert.NotNull(vertical);
        Assert.Equal(VerticalStatus.Attivo, vertical!.Status);

        var playbook = await _playbookRepository.GetActivePlaybookAsync(vertical.Id);
        Assert.NotNull(playbook);
        Assert.Equal(1, playbook!.Version);
        Assert.False(playbook.IsSuperseded);
    }

    [Fact]
    public async Task SeedCqsAsync_RunTwice_LeavesDatabaseUnchanged()
    {
        await _service.SeedCqsAsync();
        var verticalsAfterFirst = await _verticalRepository.ListAsync(includeArchived: true);

        var second = await _service.SeedCqsAsync();
        var verticalsAfterSecond = await _verticalRepository.ListAsync(includeArchived: true);

        Assert.False(second.Created);
        Assert.Single(verticalsAfterFirst);
        Assert.Single(verticalsAfterSecond);
        Assert.Equal(verticalsAfterFirst[0].Id, verticalsAfterSecond[0].Id);
    }
}
