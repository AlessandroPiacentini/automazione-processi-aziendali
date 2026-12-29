using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GECO.CRM.Infrastructure.Repositories;

public class SendJobQueue(CrmDbContext dbContext) : ISendJobQueue
{
    // Serializza la sezione critica "leggi se la chiave esiste già, altrimenti inserisci" — stesso
    // pattern di AgentDecisionRepository.AppendAsync: senza, due EnqueueIdempotentAsync
    // concorrenti con la stessa chiave potrebbero entrambi superare il controllo prima che l'altro
    // salvi. L'indice UNIQUE su IdempotencyKey resta comunque la rete di sicurezza di ultima istanza.
    private static readonly SemaphoreSlim EnqueueLock = new(1, 1);

    public async Task EnqueueAsync(SendJob job, CancellationToken cancellationToken = default) =>
        await EnqueueIdempotentAsync(job, cancellationToken);

    public async Task<(SendJob Job, bool Created)> EnqueueIdempotentAsync(SendJob job, CancellationToken cancellationToken = default)
    {
        if (job.IdempotencyKey is null)
        {
            await dbContext.SendJobs.AddAsync(job, cancellationToken);
            return (job, true);
        }

        await EnqueueLock.WaitAsync(cancellationToken);
        try
        {
            var existing = await dbContext.SendJobs.FirstOrDefaultAsync(j => j.IdempotencyKey == job.IdempotencyKey, cancellationToken);
            if (existing is not null)
            {
                return (existing, false);
            }

            await dbContext.SendJobs.AddAsync(job, cancellationToken);
            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException)
            {
                // Corsa persa contro l'indice UNIQUE: un altro chiamante ha inserito la stessa chiave
                // tra la nostra SELECT e la nostra INSERT (possibile solo tra processi/DbContext
                // diversi, non tra thread di questo stesso processo — il SemaphoreSlim li serializza
                // già). Non un errore per chi chiama: si comporta come se l'avessimo trovata subito.
                dbContext.Entry(job).State = EntityState.Detached;
                var winner = await dbContext.SendJobs.FirstOrDefaultAsync(j => j.IdempotencyKey == job.IdempotencyKey, cancellationToken)
                    ?? throw new InvalidOperationException($"Violazione UNIQUE su IdempotencyKey '{job.IdempotencyKey}' ma nessun record trovato dopo il conflitto.");
                return (winner, false);
            }

            return (job, true);
        }
        finally
        {
            EnqueueLock.Release();
        }
    }

    public Task<SendJob?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.SendJobs.FirstOrDefaultAsync(j => j.Id == id, cancellationToken);

    public async Task<IReadOnlyList<SendJob>> GetPendingAsync(int maxCount, CancellationToken cancellationToken = default)
    {
        // Calcolato qui e non nella query: SQLite tradurrebbe UtcNow con precisione al millisecondo, inferiore a quella salvata.
        var now = DateTime.UtcNow;
        return await dbContext.SendJobs
            .Where(j => j.Status == SendStatus.InCoda && j.ScheduledAt <= now)
            .OrderBy(j => j.ScheduledAt)
            .Take(maxCount)
            .ToListAsync(cancellationToken);
    }

    public Task<int> CountSentSinceAsync(DateTime sinceUtc, CancellationToken cancellationToken = default) =>
        dbContext.SendJobs.CountAsync(j => j.Status == SendStatus.Inviata && j.SentAt >= sinceUtc, cancellationToken);

    public async Task<IReadOnlyList<SendJob>> GetRecentAsync(int maxCount, CancellationToken cancellationToken = default)
    {
        return await dbContext.SendJobs
            .OrderByDescending(j => j.SentAt ?? j.ScheduledAt)
            .Take(maxCount)
            .ToListAsync(cancellationToken);
    }

    /// <summary>Il prefisso è lo stesso scritto da OutboundMailWorker sul solo fallimento reale dell'invio SMTP (non su un guard-rail/dati mancanti) — stesso pattern del tag letterale "ForbiddenPhrase" su SendJob.LastBlockedBy, nessuna costante condivisa tra i due progetti.</summary>
    private const string SmtpFailurePrefix = "SMTP: ";

    public async Task<int> GetConsecutiveSmtpFailureCountAsync(CancellationToken cancellationToken = default)
    {
        var recentAttempts = await dbContext.SendJobs
            .Where(j => j.Status == SendStatus.Inviata || (j.Status == SendStatus.Fallita && j.Error != null && j.Error.StartsWith(SmtpFailurePrefix)))
            .OrderByDescending(j => j.SentAt ?? j.FailedAt)
            .Take(50)
            .ToListAsync(cancellationToken);

        var count = 0;
        foreach (var job in recentAttempts)
        {
            if (job.Status != SendStatus.Fallita)
            {
                break;
            }
            count++;
        }

        return count;
    }
}
