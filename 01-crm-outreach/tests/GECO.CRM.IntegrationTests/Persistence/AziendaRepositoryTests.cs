using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Persistence;
using GECO.CRM.Infrastructure.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace GECO.CRM.IntegrationTests.Persistence;

public class AziendaRepositoryTests : IAsyncLifetime
{
    private SqliteConnection _connection = null!;
    private CrmDbContext _dbContext = null!;
    private AziendaRepository _repository = null!;
    private Vertical _vertical = null!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync();

        var options = new DbContextOptionsBuilder<CrmDbContext>().UseSqlite(_connection).Options;
        _dbContext = new CrmDbContext(options);
        await _dbContext.Database.MigrateAsync();
        _repository = new AziendaRepository(_dbContext);

        _vertical = Vertical.Create("cqs", "Cessione del Quinto");
        _dbContext.Verticals.Add(_vertical);
        await _dbContext.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await _dbContext.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task FindByNormalizedNameAsync_FindsAcrossCasingAndLegalForm()
    {
        var azienda = Azienda.Create(_vertical.Id, "Spedizioni Adriatiche S.r.l.", "LinkedIn");
        await _repository.AddAsync(azienda);
        await _dbContext.SaveChangesAsync();

        var found = await _repository.FindByNormalizedNameAsync(_vertical.Id, "spedizioni adriatiche");

        Assert.NotNull(found);
        Assert.Equal(azienda.Id, found!.Id);
    }

    [Fact]
    public async Task FindByPartitaIvaAsync_ReturnsMatch()
    {
        var azienda = Azienda.Create(_vertical.Id, "Spedizioni Adriatiche", "LinkedIn", partitaIva: "01234567890");
        await _repository.AddAsync(azienda);
        await _dbContext.SaveChangesAsync();

        var found = await _repository.FindByPartitaIvaAsync("01234567890");

        Assert.NotNull(found);
        Assert.Equal(azienda.Id, found!.Id);
    }

    [Fact]
    public async Task DuplicatePartitaIva_ViolatesUniqueConstraint()
    {
        var first = Azienda.Create(_vertical.Id, "Spedizioni Adriatiche", "LinkedIn", partitaIva: "01234567890");
        await _repository.AddAsync(first);
        await _dbContext.SaveChangesAsync();

        var second = Azienda.Create(_vertical.Id, "Altra Azienda", "LinkedIn", partitaIva: "01234567890");
        await _repository.AddAsync(second);

        await Assert.ThrowsAsync<DbUpdateException>(() => _dbContext.SaveChangesAsync());
    }

    [Fact]
    public async Task TwoAziendeWithNullPartitaIva_DoNotViolateUniqueConstraint()
    {
        var first = Azienda.Create(_vertical.Id, "Prima Azienda", "LinkedIn");
        var second = Azienda.Create(_vertical.Id, "Seconda Azienda", "LinkedIn");
        await _repository.AddAsync(first);
        await _repository.AddAsync(second);

        await _dbContext.SaveChangesAsync();

        Assert.Equal(2, await _dbContext.Aziende.CountAsync());
    }

    [Fact]
    public async Task SearchAsync_FiltersByVerticalStatusAndMinFitScore()
    {
        var otherVertical = Vertical.Create("dogane", "Dogane");
        _dbContext.Verticals.Add(otherVertical);

        var qualifiedHigh = Azienda.Create(_vertical.Id, "Alta Qualita", "LinkedIn");
        qualifiedHigh.Qualify(80, "buon fit");
        var qualifiedLow = Azienda.Create(_vertical.Id, "Bassa Qualita", "LinkedIn");
        qualifiedLow.Qualify(30, "fit dubbio");
        var otherVerticalAzienda = Azienda.Create(otherVertical.Id, "Altro Verticale", "LinkedIn");
        otherVerticalAzienda.Qualify(90, "ottimo fit ma altro verticale");

        await _repository.AddAsync(qualifiedHigh);
        await _repository.AddAsync(qualifiedLow);
        await _repository.AddAsync(otherVerticalAzienda);
        await _dbContext.SaveChangesAsync();

        var result = await _repository.SearchAsync(new AziendaSearchQuery(VerticalId: _vertical.Id, Status: AziendaStatus.Qualificata, MinFitScore: 50));

        var item = Assert.Single(result.Items);
        Assert.Equal(qualifiedHigh.Id, item.Id);
    }

    [Fact]
    public async Task CountActiveContactsAsync_ExcludesTerminalStages()
    {
        var azienda = Azienda.Create(_vertical.Id, "Spedizioni Adriatiche", "LinkedIn");
        await _repository.AddAsync(azienda);
        await _dbContext.SaveChangesAsync();

        var active = Contact.Create("Spedizioni Adriatiche", "Mario Rossi", "Operations", "decisori", ContactSource.LinkedIn);
        active.AssignToAzienda(azienda.Id, azienda.Name);
        var closed = Contact.Create("Spedizioni Adriatiche", "Luca Bianchi", "Operations", "decisori", ContactSource.LinkedIn);
        closed.AssignToAzienda(azienda.Id, azienda.Name);
        closed.RecordCallOutcome(Stage.Perso, "non interessati");
        _dbContext.Contacts.AddRange(active, closed);
        await _dbContext.SaveChangesAsync();

        var count = await _repository.CountActiveContactsAsync(azienda.Id);

        Assert.Equal(1, count);
    }
}
