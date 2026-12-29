using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Infrastructure.Persistence;
using GECO.CRM.Infrastructure.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace GECO.CRM.IntegrationTests.Persistence;

public class ActivityServiceTests : IAsyncLifetime
{
    private SqliteConnection _connection = null!;
    private CrmDbContext _dbContext = null!;
    private ActivityService _activityService = null!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync();

        var options = new DbContextOptionsBuilder<CrmDbContext>().UseSqlite(_connection).Options;
        _dbContext = new CrmDbContext(options);
        await _dbContext.Database.MigrateAsync();
        _activityService = new ActivityService(_dbContext);
    }

    public async Task DisposeAsync()
    {
        await _dbContext.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task GetRecentAsync_ReturnsActivitiesAcrossContacts_MostRecentFirst()
    {
        var contactA = Contact.Create("Continuafin", "Liborio Serra", "AD", "factoring", ContactSource.LinkedIn);
        var contactB = Contact.Create("Prestiesempio", "Stefano Galli", "Ufficio CQS", "factoring", ContactSource.LinkedIn);
        _dbContext.Contacts.AddRange(contactA, contactB);

        _dbContext.Activities.Add(Activity.Create(contactA.Id, ActivityType.Nota, ActivityChannel.Manuale, ActivityActor.Utente, "vecchia", DateTime.UtcNow.AddDays(-2)));
        var newest = Activity.Create(contactB.Id, ActivityType.EmailRisposta, ActivityChannel.Email, ActivityActor.Worker, "recente", DateTime.UtcNow);
        _dbContext.Activities.Add(newest);
        await _dbContext.SaveChangesAsync();
        _dbContext.ChangeTracker.Clear();

        var recent = await _activityService.GetRecentAsync(10);

        Assert.Equal(2, recent.Count);
        Assert.Equal(newest.Id, recent[0].Id);
        Assert.Equal(contactB.Id, recent[0].ContactId);
    }

    [Fact]
    public async Task GetRecentAsync_RespectsMaxCount()
    {
        var contact = Contact.Create("Omegafin", "Elena Bianchi", "Ruolo", "factoring", ContactSource.LinkedIn);
        _dbContext.Contacts.Add(contact);
        for (var i = 0; i < 5; i++)
        {
            _dbContext.Activities.Add(Activity.Create(contact.Id, ActivityType.Nota, ActivityChannel.Manuale, ActivityActor.Utente, $"nota {i}"));
        }
        await _dbContext.SaveChangesAsync();

        var recent = await _activityService.GetRecentAsync(3);

        Assert.Equal(3, recent.Count);
    }

    [Fact]
    public async Task AddActivityAsync_ExactDuplicate_ReturnsExistingWithoutInsertingAgain()
    {
        var contact = Contact.Create("Deltafin", "Fabio Conti", "VP", "credito", ContactSource.RicercaMail);
        _dbContext.Contacts.Add(contact);
        await _dbContext.SaveChangesAsync();
        var timestamp = new DateTime(2026, 7, 1, 9, 0, 0, DateTimeKind.Utc);

        var first = await _activityService.AddActivityAsync(
            contact.Id, ActivityType.EmailInviata, ActivityChannel.Email, ActivityActor.Worker,
            "Template: ricerca-01", timestamp, templateKey: "ricerca-01");
        await _dbContext.SaveChangesAsync();

        var second = await _activityService.AddActivityAsync(
            contact.Id, ActivityType.EmailInviata, ActivityChannel.Email, ActivityActor.Worker,
            "Template: ricerca-01", timestamp, templateKey: "ricerca-01");
        await _dbContext.SaveChangesAsync();

        Assert.Equal(first.Id, second.Id);
        Assert.Equal(1, await _dbContext.Activities.CountAsync(a => a.ContactId == contact.Id));
    }

    [Fact]
    public async Task AddActivityAsync_SameContactDifferentText_InsertsBothAsLegitimateReplies()
    {
        var contact = Contact.Create("Deltafin", "Fabio Conti", "VP", "credito", ContactSource.RicercaMail);
        _dbContext.Contacts.Add(contact);
        await _dbContext.SaveChangesAsync();
        var timestamp = new DateTime(2026, 7, 1, 9, 0, 0, DateTimeKind.Utc);

        await _activityService.AddActivityAsync(
            contact.Id, ActivityType.EmailRisposta, ActivityChannel.Email, ActivityActor.Worker,
            "Prima risposta", timestamp, outcome: ActivityOutcome.Neutra);
        await _dbContext.SaveChangesAsync();

        await _activityService.AddActivityAsync(
            contact.Id, ActivityType.EmailRisposta, ActivityChannel.Email, ActivityActor.Worker,
            "Seconda risposta, diversa", timestamp, outcome: ActivityOutcome.Positiva);
        await _dbContext.SaveChangesAsync();

        Assert.Equal(2, await _dbContext.Activities.CountAsync(a => a.ContactId == contact.Id));
    }
}
