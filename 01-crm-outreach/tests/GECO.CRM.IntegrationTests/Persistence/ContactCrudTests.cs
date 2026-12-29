using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace GECO.CRM.IntegrationTests.Persistence;

public class ContactCrudTests : IAsyncLifetime
{
    private SqliteConnection _connection = null!;
    private CrmDbContext _dbContext = null!;

    public async Task InitializeAsync()
    {
        // ":memory:" viene distrutto alla chiusura della connessione: va tenuta aperta per tutta la vita del test.
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync();

        var options = new DbContextOptionsBuilder<CrmDbContext>()
            .UseSqlite(_connection)
            .Options;

        _dbContext = new CrmDbContext(options);
        await _dbContext.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        await _dbContext.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task Contact_CanBeCreatedReadUpdatedAndDeleted_WithActivityTimeline()
    {
        var contact = Contact.Create("Alfafinance", "Tommaso Verdini", "Responsabile AML e Compliance", "factoring", ContactSource.LinkedIn);
        contact.MarkBounced("550 5.1.1 user unknown");

        _dbContext.Contacts.Add(contact);
        await _dbContext.SaveChangesAsync();
        _dbContext.ChangeTracker.Clear();

        var loaded = await _dbContext.Contacts
            .Include(c => c.Activities)
            .SingleAsync(c => c.Id == contact.Id);

        Assert.Equal("Alfafinance", loaded.Company);
        Assert.Equal(EmailStatus.Bounced, loaded.EmailStatus);
        var activity = Assert.Single(loaded.Activities);
        Assert.Equal(ActivityType.EmailBounce, activity.Type);
        Assert.Equal("550 5.1.1 user unknown", activity.Text);

        loaded.Company = "Alfafinance SpA";
        await _dbContext.SaveChangesAsync();
        _dbContext.ChangeTracker.Clear();

        var updated = await _dbContext.Contacts.SingleAsync(c => c.Id == contact.Id);
        Assert.Equal("Alfafinance SpA", updated.Company);

        _dbContext.Contacts.Remove(updated);
        await _dbContext.SaveChangesAsync();

        Assert.Equal(0, await _dbContext.Contacts.CountAsync());
        Assert.Equal(0, await _dbContext.Activities.CountAsync());
    }
}
