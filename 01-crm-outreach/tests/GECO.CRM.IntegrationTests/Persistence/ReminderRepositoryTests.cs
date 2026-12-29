using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Infrastructure.Persistence;
using GECO.CRM.Infrastructure.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace GECO.CRM.IntegrationTests.Persistence;

public class ReminderRepositoryTests : IAsyncLifetime
{
    private SqliteConnection _connection = null!;
    private CrmDbContext _dbContext = null!;
    private ReminderRepository _repository = null!;
    private Contact _contact = null!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync();

        var options = new DbContextOptionsBuilder<CrmDbContext>().UseSqlite(_connection).Options;
        _dbContext = new CrmDbContext(options);
        await _dbContext.Database.MigrateAsync();
        _repository = new ReminderRepository(_dbContext);

        _contact = Contact.Create("Banca Esempio", "Marco Fontana", "CFO", "credito", ContactSource.LinkedIn);
        _dbContext.Contacts.Add(_contact);
        await _dbContext.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await _dbContext.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task AddAsync_PersistsReminder_RetrievableById()
    {
        var reminder = Reminder.Create(_contact.Id, new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc), "Richiamare per preventivo", "Alessandro");
        await _repository.AddAsync(reminder);
        await _dbContext.SaveChangesAsync();

        var loaded = await _repository.GetByIdAsync(reminder.Id);

        Assert.NotNull(loaded);
        Assert.Equal("Richiamare per preventivo", loaded!.Text);
        Assert.Equal(ReminderStatus.Aperto, loaded.Status);
    }

    [Fact]
    public async Task GetOpenAsync_ExcludesClosedReminders_OrderedByDueDate()
    {
        var far = Reminder.Create(_contact.Id, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), "Follow-up di fine anno", "Alessandro");
        var near = Reminder.Create(_contact.Id, new DateTime(2026, 8, 15, 0, 0, 0, DateTimeKind.Utc), "Richiamare la prossima settimana", "Alessandro");
        var done = Reminder.Create(_contact.Id, new DateTime(2026, 8, 1, 0, 0, 0, DateTimeKind.Utc), "Già gestito", "Alessandro");
        done.Close(ReminderStatus.Fatto);
        await _repository.AddAsync(far);
        await _repository.AddAsync(near);
        await _repository.AddAsync(done);
        await _dbContext.SaveChangesAsync();

        var open = await _repository.GetOpenAsync();

        Assert.Equal(2, open.Count);
        Assert.Equal(near.Id, open[0].Id);
        Assert.Equal(far.Id, open[1].Id);
    }

    [Fact]
    public async Task GetOpenAsync_FiltersDueBefore()
    {
        var overdue = Reminder.Create(_contact.Id, new DateTime(2026, 8, 5, 0, 0, 0, DateTimeKind.Utc), "Scaduto", "Alessandro");
        var future = Reminder.Create(_contact.Id, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), "Lontano", "Alessandro");
        await _repository.AddAsync(overdue);
        await _repository.AddAsync(future);
        await _dbContext.SaveChangesAsync();

        var dueSoon = await _repository.GetOpenAsync(dueBefore: new DateTime(2026, 8, 31, 0, 0, 0, DateTimeKind.Utc));

        var result = Assert.Single(dueSoon);
        Assert.Equal(overdue.Id, result.Id);
    }

    [Fact]
    public async Task GetByContactAsync_ReturnsOnlyThatContactsReminders()
    {
        var otherContact = Contact.Create("Betacredit", "Giulio Marini", "Direttore", "factoring", ContactSource.LinkedIn);
        _dbContext.Contacts.Add(otherContact);
        var mine = Reminder.Create(_contact.Id, DateTime.UtcNow, "Mio", "Alessandro");
        var theirs = Reminder.Create(otherContact.Id, DateTime.UtcNow, "Altrui", "Alessandro");
        await _repository.AddAsync(mine);
        await _repository.AddAsync(theirs);
        await _dbContext.SaveChangesAsync();

        var result = await _repository.GetByContactAsync(_contact.Id);

        var reminder = Assert.Single(result);
        Assert.Equal(mine.Id, reminder.Id);
    }
}
