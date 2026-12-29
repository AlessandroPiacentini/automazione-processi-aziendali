using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Infrastructure.Persistence;
using GECO.CRM.Infrastructure.Seeding;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace GECO.CRM.IntegrationTests.Seeding;

public class AziendaBackfillServiceTests : IAsyncLifetime
{
    private SqliteConnection _connection = null!;
    private CrmDbContext _dbContext = null!;
    private AziendaBackfillService _service = null!;
    private Vertical _cqs = null!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync();

        var options = new DbContextOptionsBuilder<CrmDbContext>().UseSqlite(_connection).Options;
        _dbContext = new CrmDbContext(options);
        await _dbContext.Database.MigrateAsync();
        _service = new AziendaBackfillService(_dbContext, NullLogger<AziendaBackfillService>.Instance);

        _cqs = Vertical.Create("cqs", "Cessione del Quinto");
        _dbContext.Verticals.Add(_cqs);
        await _dbContext.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await _dbContext.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task RunAsync_WithoutCqsVertical_Throws()
    {
        // DB nuovo, senza il seed di T10.1: la dipendenza va dichiarata, non aggirata.
        await using var freshConnection = new SqliteConnection("Data Source=:memory:");
        await freshConnection.OpenAsync();
        var options = new DbContextOptionsBuilder<CrmDbContext>().UseSqlite(freshConnection).Options;
        await using var freshDbContext = new CrmDbContext(options);
        await freshDbContext.Database.MigrateAsync();
        var service = new AziendaBackfillService(freshDbContext, NullLogger<AziendaBackfillService>.Instance);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.RunAsync());
    }

    [Fact]
    public async Task RunAsync_ThreeContactsInTwoCompanies_CreatesTwoAziendeAndThreeLinks()
    {
        var c1 = Contact.Create("Spedizioni Adriatiche", "Mario Rossi", "Operations", "decisori", ContactSource.LinkedIn);
        var c2 = Contact.Create("Spedizioni Adriatiche Srl", "Luca Bianchi", "Direttore", "decisori", ContactSource.LinkedIn);
        var c3 = Contact.Create("Trasporti Meridionali", "Anna Verdi", "CEO", "decisori", ContactSource.LinkedIn);
        _dbContext.Contacts.AddRange(c1, c2, c3);
        await _dbContext.SaveChangesAsync();

        var result = await _service.RunAsync();

        Assert.Equal(2, result.AziendeCreated);
        Assert.Equal(3, result.ContactsLinkedToAzienda);
        Assert.Equal(2, await _dbContext.Aziende.CountAsync());

        var reloaded = await _dbContext.Contacts.ToListAsync();
        Assert.All(reloaded, c => Assert.NotNull(c.AziendaId));
        Assert.Equal(2, reloaded.Select(c => c.AziendaId).Distinct().Count());
    }

    [Fact]
    public async Task RunAsync_AssignsContactsWithoutVerticalToCqs()
    {
        var contact = Contact.Create("Spedizioni Adriatiche", "Mario Rossi", "Operations", "decisori", ContactSource.LinkedIn);
        _dbContext.Contacts.Add(contact);
        await _dbContext.SaveChangesAsync();

        var result = await _service.RunAsync();

        Assert.Equal(1, result.ContactsAssignedToVertical);
        var reloaded = await _dbContext.Contacts.SingleAsync();
        Assert.Equal(_cqs.Id, reloaded.VerticalId);
    }

    [Fact]
    public async Task RunAsync_RunTwice_DoesNotDuplicateAziendeOrRelink()
    {
        var contact = Contact.Create("Spedizioni Adriatiche", "Mario Rossi", "Operations", "decisori", ContactSource.LinkedIn);
        _dbContext.Contacts.Add(contact);
        await _dbContext.SaveChangesAsync();

        await _service.RunAsync();
        var secondRun = await _service.RunAsync();

        Assert.Equal(0, secondRun.AziendeCreated);
        Assert.Equal(0, secondRun.ContactsLinkedToAzienda);
        Assert.Equal(0, secondRun.ContactsAssignedToVertical);
        Assert.Equal(1, await _dbContext.Aziende.CountAsync());
    }

    [Fact]
    public async Task RunAsync_GmailAddress_DoesNotProduceEmailDomain()
    {
        var contact = Contact.Create("Spedizioni Adriatiche", "Mario Rossi", "Operations", "decisori", ContactSource.LinkedIn);
        contact.UpdateEmail("mario.rossi@gmail.com", EmailSource.PatternDedotto);
        contact.SetEmailStatus(EmailStatus.Verificata);
        _dbContext.Contacts.Add(contact);
        await _dbContext.SaveChangesAsync();

        await _service.RunAsync();

        var azienda = await _dbContext.Aziende.SingleAsync();
        Assert.Null(azienda.EmailDomain);
    }

    [Fact]
    public async Task RunAsync_VerifiedNonGenericEmail_SetsEmailDomain()
    {
        var contact = Contact.Create("Spedizioni Adriatiche", "Mario Rossi", "Operations", "decisori", ContactSource.LinkedIn);
        contact.UpdateEmail("mario.rossi@spedizioniadriatiche.example", EmailSource.PatternDedotto);
        contact.SetEmailStatus(EmailStatus.Verificata);
        _dbContext.Contacts.Add(contact);
        await _dbContext.SaveChangesAsync();

        await _service.RunAsync();

        var azienda = await _dbContext.Aziende.SingleAsync();
        Assert.Equal("spedizioniadriatiche.example", azienda.EmailDomain);
    }

    [Fact]
    public async Task RunAsync_ProbableEmail_DoesNotProduceEmailDomain()
    {
        var contact = Contact.Create("Spedizioni Adriatiche", "Mario Rossi", "Operations", "decisori", ContactSource.LinkedIn);
        contact.UpdateEmail("mario.rossi@spedizioniadriatiche.example", EmailSource.PatternDedotto); // resta Probabile
        _dbContext.Contacts.Add(contact);
        await _dbContext.SaveChangesAsync();

        await _service.RunAsync();

        var azienda = await _dbContext.Aziende.SingleAsync();
        Assert.Null(azienda.EmailDomain);
    }
}
