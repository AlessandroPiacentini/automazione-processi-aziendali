using GECO.CRM.Domain.Enums;
using GECO.CRM.Infrastructure.Experiments;
using GECO.CRM.Infrastructure.Persistence;
using GECO.CRM.Infrastructure.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace GECO.CRM.IntegrationTests.Experiments;

/// <summary>T16.1 punto 4 — un solo challenger attivo per TemplateKey; un secondo tentativo è un errore esplicito.</summary>
public class TemplateVersionServiceTests : IAsyncLifetime
{
    private SqliteConnection _connection = null!;
    private CrmDbContext _dbContext = null!;
    private TemplateVersionService _service = null!;
    private MessageTemplateVersionRepository _repository = null!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync();

        var options = new DbContextOptionsBuilder<CrmDbContext>().UseSqlite(_connection).Options;
        _dbContext = new CrmDbContext(options);
        await _dbContext.Database.MigrateAsync();

        _repository = new MessageTemplateVersionRepository(_dbContext);
        _service = new TemplateVersionService(_repository, new UnitOfWork(_dbContext));
    }

    public async Task DisposeAsync()
    {
        await _dbContext.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task CreateVersionAsync_FirstChampion_CreatesVersion1()
    {
        var version = await _service.CreateVersionAsync("ricerca-01", "champion", "Oggetto", "<p>Corpo</p>", "Versione iniziale");

        Assert.Equal(1, version.Version);
        Assert.Equal("champion", version.ExperimentArm);
        Assert.Equal(TemplateArmStatus.Attivo, version.Status);
    }

    [Fact]
    public async Task CreateVersionAsync_SecondVersionSameTemplateKey_IncrementsVersionNumber()
    {
        await _service.CreateVersionAsync("ricerca-01", "champion", "Oggetto", "<p>Corpo</p>", "Versione iniziale");

        var challenger = await _service.CreateVersionAsync("ricerca-01", "challenger-a", "Oggetto B", "<p>Corpo B</p>", "Primo esperimento");

        Assert.Equal(2, challenger.Version);
    }

    [Fact]
    public async Task CreateVersionAsync_SecondActiveChallengerSameTemplateKey_Throws()
    {
        await _service.CreateVersionAsync("ricerca-01", "champion", "Oggetto", "<p>Corpo</p>", "Versione iniziale");
        await _service.CreateVersionAsync("ricerca-01", "challenger-a", "Oggetto B", "<p>Corpo B</p>", "Primo esperimento");

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.CreateVersionAsync("ricerca-01", "challenger-b", "Oggetto C", "<p>Corpo C</p>", "Secondo esperimento"));

        Assert.Contains("challenger-a", ex.Message);
    }

    [Fact]
    public async Task CreateVersionAsync_SecondChampionAfterFirst_IsAllowed_NoChallengerConstraint()
    {
        // Il vincolo "un solo challenger attivo" si applica solo ai bracci ≠ champion — un nuovo
        // champion (es. dopo che il precedente è stato ritirato/promosso) non è mai bloccato da questo.
        await _service.CreateVersionAsync("ricerca-01", "champion", "Oggetto", "<p>Corpo</p>", "Versione iniziale");

        var secondChampion = await _service.CreateVersionAsync("ricerca-01", "champion", "Oggetto v2", "<p>Corpo v2</p>", "Correzione refuso");

        Assert.Equal(2, secondChampion.Version);
    }

    [Fact]
    public async Task CreateVersionAsync_ChallengerAfterPreviousRetired_IsAllowed()
    {
        await _service.CreateVersionAsync("ricerca-01", "champion", "Oggetto", "<p>Corpo</p>", "Versione iniziale");
        var firstChallenger = await _service.CreateVersionAsync("ricerca-01", "challenger-a", "Oggetto B", "<p>Corpo B</p>", "Primo esperimento");

        var tracked = await _repository.GetByIdAsync(firstChallenger.Id);
        tracked!.Retire();
        await _dbContext.SaveChangesAsync();

        var secondChallenger = await _service.CreateVersionAsync("ricerca-01", "challenger-b", "Oggetto C", "<p>Corpo C</p>", "Secondo esperimento");

        Assert.Equal("challenger-b", secondChallenger.ExperimentArm);
    }
}
