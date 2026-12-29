using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Infrastructure.Persistence;
using GECO.CRM.Infrastructure.Seeding;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace GECO.CRM.IntegrationTests.Seeding;

public class ActivityBackfillServiceTests : IAsyncLifetime
{
    private SqliteConnection _connection = null!;
    private CrmDbContext _dbContext = null!;
    private ActivityBackfillService _service = null!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync();

        var options = new DbContextOptionsBuilder<CrmDbContext>().UseSqlite(_connection).Options;
        _dbContext = new CrmDbContext(options);
        await _dbContext.Database.MigrateAsync();
        _service = new ActivityBackfillService(_dbContext, NullLogger<ActivityBackfillService>.Instance);
    }

    public async Task DisposeAsync()
    {
        await _dbContext.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task RunAsync_ParsesLegacyTemplateTextIntoTemplateKey()
    {
        var contact = Contact.Create("Alfafinance", "Tommaso Verdini", "Compliance", "factoring", ContactSource.LinkedIn);
        _dbContext.Contacts.Add(contact);
        var legacyActivity = Activity.Create(contact.Id, ActivityType.EmailInviata, ActivityChannel.Email, ActivityActor.Worker, "Template: ricerca-01");
        _dbContext.Activities.Add(legacyActivity);
        await _dbContext.SaveChangesAsync();

        var result = await _service.RunAsync();

        Assert.Equal(1, result.TemplateKeysBackfilled);
        var reloaded = await _dbContext.Activities.FindAsync(legacyActivity.Id);
        Assert.Equal("ricerca-01", reloaded!.TemplateKey);
    }

    [Fact]
    public async Task RunAsync_ClassifiesExistingReplies_LoggingEachAssignment()
    {
        var contact = Contact.Create("Betacredit", "Giulio Marini", "Direttore", "factoring", ContactSource.RicercaMail);
        _dbContext.Contacts.Add(contact);
        var reply = Activity.Create(contact.Id, ActivityType.EmailRisposta, ActivityChannel.Email, ActivityActor.Worker, "Interessante, fissiamo una demo");
        _dbContext.Activities.Add(reply);
        await _dbContext.SaveChangesAsync();

        var result = await _service.RunAsync();

        Assert.Equal(1, result.OutcomesBackfilled);
        Assert.Contains(result.Assignments, a => a.Contains("Positiva"));
        var reloaded = await _dbContext.Activities.FindAsync(reply.Id);
        Assert.Equal(ActivityOutcome.Positiva, reloaded!.Outcome);
    }

    [Fact]
    public async Task RunAsync_IsIdempotent_SkipsAlreadyBackfilledActivities()
    {
        var contact = Contact.Create("Deltafin", "Fabio Conti", "VP", "credito", ContactSource.RicercaMail);
        _dbContext.Contacts.Add(contact);
        var activity = Activity.Create(contact.Id, ActivityType.EmailInviata, ActivityChannel.Email, ActivityActor.Worker, "Template: cqs-vertici");
        _dbContext.Activities.Add(activity);
        await _dbContext.SaveChangesAsync();

        await _service.RunAsync();
        var secondRun = await _service.RunAsync();

        Assert.Equal(0, secondRun.TemplateKeysBackfilled);
    }

    [Fact]
    public async Task RunAsync_DoesNotTouchActivitiesWithFieldsAlreadySet()
    {
        var contact = Contact.Create("Zetacredit", "Tessa Moretti", "Presidente", "credito", ContactSource.RicercaMail);
        _dbContext.Contacts.Add(contact);
        contact.MarkEmailSent("ricerca-01"); // già valorizza TemplateKey correttamente (non legacy)
        await _dbContext.SaveChangesAsync();

        var result = await _service.RunAsync();

        Assert.Equal(0, result.TemplateKeysBackfilled);
    }
}
