using GECO.CRM.Domain.Entities;
using GECO.CRM.Infrastructure.Persistence;
using GECO.CRM.Infrastructure.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace GECO.CRM.IntegrationTests.Persistence;

public class SendJobQueueTests : IAsyncLifetime
{
    private SqliteConnection _connection = null!;
    private CrmDbContext _dbContext = null!;
    private SendJobQueue _queue = null!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync();

        var options = new DbContextOptionsBuilder<CrmDbContext>().UseSqlite(_connection).Options;
        _dbContext = new CrmDbContext(options);
        await _dbContext.Database.MigrateAsync();
        _queue = new SendJobQueue(_dbContext);
    }

    public async Task DisposeAsync()
    {
        await _dbContext.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task GetRecentAsync_OrdersBySentAtOrScheduledAt_MostRecentFirst()
    {
        var older = SendJob.Create(Guid.NewGuid(), "ricerca-01", DateTime.UtcNow.AddHours(-2));
        var sentInBetween = SendJob.Create(Guid.NewGuid(), "ricerca-01", DateTime.UtcNow.AddHours(-3));
        sentInBetween.MarkSent(); // SentAt = adesso, più recente di entrambi gli ScheduledAt
        var newest = SendJob.Create(Guid.NewGuid(), "ricerca-01", DateTime.UtcNow.AddHours(-1));

        await _queue.EnqueueAsync(older);
        await _queue.EnqueueAsync(sentInBetween);
        await _queue.EnqueueAsync(newest);
        await _dbContext.SaveChangesAsync();
        _dbContext.ChangeTracker.Clear();

        var recent = await _queue.GetRecentAsync(10);

        Assert.Equal(3, recent.Count);
        Assert.Equal(sentInBetween.Id, recent[0].Id); // SentAt (adesso) batte gli ScheduledAt nel passato
        Assert.Equal(newest.Id, recent[1].Id);
        Assert.Equal(older.Id, recent[2].Id);
    }

    [Fact]
    public async Task GetRecentAsync_RespectsMaxCount()
    {
        for (var i = 0; i < 5; i++)
        {
            await _queue.EnqueueAsync(SendJob.Create(Guid.NewGuid(), "ricerca-01"));
        }
        await _dbContext.SaveChangesAsync();

        var recent = await _queue.GetRecentAsync(3);

        Assert.Equal(3, recent.Count);
    }

    [Fact]
    public async Task EnqueueIdempotentAsync_SameKeyTwice_ReturnsSameJob_SecondCreatedFalse()
    {
        var contactId = Guid.NewGuid();
        var key = $"{contactId}:ricerca-01:0:20260820";

        var (first, firstCreated) = await _queue.EnqueueIdempotentAsync(SendJob.Create(contactId, "ricerca-01", idempotencyKey: key));
        var (second, secondCreated) = await _queue.EnqueueIdempotentAsync(SendJob.Create(contactId, "ricerca-01", idempotencyKey: key));

        Assert.True(firstCreated);
        Assert.False(secondCreated);
        Assert.Equal(first.Id, second.Id);
        Assert.Single(await _dbContext.SendJobs.Where(j => j.IdempotencyKey == key).ToListAsync());
    }

    [Fact]
    public async Task EnqueueIdempotentAsync_ConcurrentSameKey_ProducesOneRecord_NoUnhandledException()
    {
        var contactId = Guid.NewGuid();
        var key = $"{contactId}:ricerca-01:0:20260820";

        // Ogni chiamata concorrente usa il proprio DbContext sulla stessa connessione — come farebbero
        // due richieste MCP concorrenti in produzione, ciascuna con il proprio scope.
        async Task<(SendJob Job, bool Created)> EnqueueOnFreshContextAsync()
        {
            var options = new DbContextOptionsBuilder<CrmDbContext>().UseSqlite(_connection).Options;
            await using var context = new CrmDbContext(options);
            var queue = new SendJobQueue(context);
            return await queue.EnqueueIdempotentAsync(SendJob.Create(contactId, "ricerca-01", idempotencyKey: key));
        }

        var results = await Task.WhenAll(EnqueueOnFreshContextAsync(), EnqueueOnFreshContextAsync(), EnqueueOnFreshContextAsync());

        Assert.Single(results, r => r.Created);
        Assert.Equal(2, results.Count(r => !r.Created));
        var distinctIds = results.Select(r => r.Job.Id).Distinct().ToList();
        Assert.Single(distinctIds);

        _dbContext.ChangeTracker.Clear();
        Assert.Single(await _dbContext.SendJobs.Where(j => j.IdempotencyKey == key).ToListAsync());
    }

    [Fact]
    public async Task EnqueueIdempotentAsync_SameContactAndTemplateDifferentDays_ProducesTwoJobs()
    {
        var contactId = Guid.NewGuid();
        var keyToday = $"{contactId}:ricerca-01:0:20260820";
        var keyTomorrow = $"{contactId}:ricerca-01:0:20260821";

        var (_, createdToday) = await _queue.EnqueueIdempotentAsync(SendJob.Create(contactId, "ricerca-01", idempotencyKey: keyToday));
        var (_, createdTomorrow) = await _queue.EnqueueIdempotentAsync(SendJob.Create(contactId, "ricerca-01", idempotencyKey: keyTomorrow));

        Assert.True(createdToday);
        Assert.True(createdTomorrow);
        Assert.Equal(2, await _dbContext.SendJobs.CountAsync());
    }

    [Fact]
    public async Task EnqueueAsync_WithoutIdempotencyKey_BehavesAsBeforeT12_4_NoAutoSave()
    {
        var job = SendJob.Create(Guid.NewGuid(), "ricerca-01");

        await _queue.EnqueueAsync(job);

        // Nessun salvataggio automatico: il job è "Added" ma non ancora persistito finché il
        // chiamante non chiama SaveChangesAsync — comportamento invariato rispetto a prima di T12.4.
        Assert.Equal(EntityState.Added, _dbContext.Entry(job).State);
    }
}
