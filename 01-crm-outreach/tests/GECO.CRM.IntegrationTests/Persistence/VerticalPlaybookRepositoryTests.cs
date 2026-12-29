using GECO.CRM.Domain.Entities;
using GECO.CRM.Infrastructure.Persistence;
using GECO.CRM.Infrastructure.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace GECO.CRM.IntegrationTests.Persistence;

public class VerticalPlaybookRepositoryTests : IAsyncLifetime
{
    private const string ValidPlaybookContent = """
        {
          "fonti": [{"nome": "a"}, {"nome": "b"}],
          "angoli": [{"id": "1", "prova": "prova uno"}, {"id": "2", "prova": "prova due"}],
          "soglie": {"cap_giornaliero": 25},
          "vincoli_normativi": []
        }
        """;

    private SqliteConnection _connection = null!;
    private CrmDbContext _dbContext = null!;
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
    }

    public async Task DisposeAsync()
    {
        await _dbContext.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task GetActivePlaybookAsync_WithTwoVersions_ReturnsOnlyNonSuperseded()
    {
        var vertical = Vertical.Create("dogane", "Dogane");
        await _verticalRepository.AddAsync(vertical);
        var v1 = Playbook.Create(vertical.Id, ValidPlaybookContent, "bozza iniziale", "Alessandro");
        await _playbookRepository.AddAsync(v1);
        await _dbContext.SaveChangesAsync();

        var v2 = v1.CreateNextVersion(ValidPlaybookContent, "aggiornamento angoli", "Analyst");
        await _playbookRepository.AddAsync(v2);
        await _dbContext.SaveChangesAsync();

        var active = await _playbookRepository.GetActivePlaybookAsync(vertical.Id);

        Assert.NotNull(active);
        Assert.Equal(v2.Id, active!.Id);
        Assert.Equal(2, active.Version);
    }

    [Fact]
    public async Task ListVersionsAsync_ReturnsAllVersionsNewestFirst()
    {
        var vertical = Vertical.Create("dogane", "Dogane");
        await _verticalRepository.AddAsync(vertical);
        var v1 = Playbook.Create(vertical.Id, ValidPlaybookContent, "bozza iniziale", "Alessandro");
        await _playbookRepository.AddAsync(v1);
        await _dbContext.SaveChangesAsync();
        var v2 = v1.CreateNextVersion(ValidPlaybookContent, "aggiornamento", "Analyst");
        await _playbookRepository.AddAsync(v2);
        await _dbContext.SaveChangesAsync();

        var versions = await _playbookRepository.ListVersionsAsync(vertical.Id);

        Assert.Equal(2, versions.Count);
        Assert.Equal(2, versions[0].Version);
        Assert.Equal(1, versions[1].Version);
    }

    [Fact]
    public async Task DuplicateVerticalKey_ViolatesUniqueConstraint()
    {
        var first = Vertical.Create("dogane", "Dogane");
        await _verticalRepository.AddAsync(first);
        await _dbContext.SaveChangesAsync();

        var second = Vertical.Create("DOGANE", "Dogane bis");
        await _verticalRepository.AddAsync(second);

        await Assert.ThrowsAsync<DbUpdateException>(() => _dbContext.SaveChangesAsync());
    }

    [Fact]
    public async Task GetByKeyAsync_ReturnsMatchingVertical()
    {
        var vertical = Vertical.Create("dogane", "Dogane");
        await _verticalRepository.AddAsync(vertical);
        await _dbContext.SaveChangesAsync();

        var found = await _verticalRepository.GetByKeyAsync("dogane");

        Assert.NotNull(found);
        Assert.Equal(vertical.Id, found!.Id);
    }

    [Fact]
    public async Task ListAsync_ExcludesArchivedByDefault()
    {
        var active = Vertical.Create("dogane", "Dogane");
        var archived = Vertical.Create("cad", "CAD");
        archived.Archive("mai decollato");
        await _verticalRepository.AddAsync(active);
        await _verticalRepository.AddAsync(archived);
        await _dbContext.SaveChangesAsync();

        var visible = await _verticalRepository.ListAsync();

        var result = Assert.Single(visible);
        Assert.Equal(active.Id, result.Id);
    }
}
