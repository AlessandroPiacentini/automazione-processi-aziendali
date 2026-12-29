using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Persistence;
using GECO.CRM.Infrastructure.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace GECO.CRM.IntegrationTests.Persistence;

public class ContactSearchVerticalAziendaFilterTests : IAsyncLifetime
{
    private SqliteConnection _connection = null!;
    private CrmDbContext _dbContext = null!;
    private ContactRepository _repository = null!;
    private Vertical _cqs = null!;
    private Vertical _dogane = null!;
    private Azienda _azienda = null!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync();

        var options = new DbContextOptionsBuilder<CrmDbContext>().UseSqlite(_connection).Options;
        _dbContext = new CrmDbContext(options);
        await _dbContext.Database.MigrateAsync();
        _repository = new ContactRepository(_dbContext);

        _cqs = Vertical.Create("cqs", "Cessione del Quinto");
        _dogane = Vertical.Create("dogane", "Dogane");
        _dbContext.Verticals.AddRange(_cqs, _dogane);
        _azienda = Azienda.Create(_cqs.Id, "Spedizioni Adriatiche", "LinkedIn");
        _dbContext.Aziende.Add(_azienda);
        await _dbContext.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await _dbContext.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task SearchAsync_FilteredByVerticalId_ExcludesOtherVerticals()
    {
        var cqsContact = Contact.Create("Spedizioni Adriatiche", "Mario Rossi", "Operations", "decisori", ContactSource.LinkedIn);
        cqsContact.AssignToVertical(_cqs.Id);
        var doganeContact = Contact.Create("Altra Azienda", "Luca Bianchi", "Operations", "decisori", ContactSource.LinkedIn);
        doganeContact.AssignToVertical(_dogane.Id);
        _dbContext.Contacts.AddRange(cqsContact, doganeContact);
        await _dbContext.SaveChangesAsync();

        var result = await _repository.SearchAsync(new ContactSearchQuery(VerticalId: _cqs.Id));

        var item = Assert.Single(result.Items);
        Assert.Equal(cqsContact.Id, item.Id);
    }

    [Fact]
    public async Task SearchAsync_FilteredByAziendaId_ReturnsOnlyLinkedContacts()
    {
        var linked = Contact.Create("Spedizioni Adriatiche", "Mario Rossi", "Operations", "decisori", ContactSource.LinkedIn);
        linked.AssignToAzienda(_azienda.Id, _azienda.Name);
        var unlinked = Contact.Create("Altra Azienda", "Luca Bianchi", "Operations", "decisori", ContactSource.LinkedIn);
        _dbContext.Contacts.AddRange(linked, unlinked);
        await _dbContext.SaveChangesAsync();

        var result = await _repository.SearchAsync(new ContactSearchQuery(AziendaId: _azienda.Id));

        var item = Assert.Single(result.Items);
        Assert.Equal(linked.Id, item.Id);
    }

    [Fact]
    public async Task SearchAsync_PopulatesAziendaByContact_OnlyForLinkedContacts()
    {
        var linked = Contact.Create("Spedizioni Adriatiche", "Mario Rossi", "Operations", "decisori", ContactSource.LinkedIn);
        linked.AssignToAzienda(_azienda.Id, _azienda.Name);
        var unlinked = Contact.Create("Altra Azienda", "Luca Bianchi", "Operations", "decisori", ContactSource.LinkedIn);
        _dbContext.Contacts.AddRange(linked, unlinked);
        await _dbContext.SaveChangesAsync();

        var result = await _repository.SearchAsync(new ContactSearchQuery(PageSize: 50));

        Assert.NotNull(result.AziendaByContact);
        Assert.True(result.AziendaByContact!.ContainsKey(linked.Id));
        Assert.False(result.AziendaByContact.ContainsKey(unlinked.Id));
        Assert.Equal(_azienda.Id, result.AziendaByContact[linked.Id].Id);
    }
}
