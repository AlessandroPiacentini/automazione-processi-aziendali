using GECO.CRM.Domain.Enums;
using GECO.CRM.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace GECO.CRM.Infrastructure.Predictions;

public sealed record PredictionResolverResult(int Resolved, int Skipped);

/// <summary>
/// Risolve le predizioni con orizzonte scaduto interrogando le Activity del contatto a cui si
/// riferisce la decisione. Idempotente: rieseguito su predizioni già risolte non le ritocca
/// (filtrate a monte su ActualOutcome == null).
/// </summary>
public class PredictionResolverService(CrmDbContext dbContext, ILogger<PredictionResolverService> logger)
{
    public async Task<PredictionResolverResult> RunAsync(CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var due = await dbContext.Predictions
            .Where(p => p.HorizonAt <= now && p.ActualOutcome == null)
            .ToListAsync(cancellationToken);

        var resolved = 0;
        var skipped = 0;

        foreach (var prediction in due)
        {
            var decision = await dbContext.AgentDecisions.AsNoTracking()
                .FirstOrDefaultAsync(d => d.Id == prediction.DecisionId, cancellationToken);

            if (decision is null || !decision.Target.StartsWith("Contact:", StringComparison.Ordinal) ||
                !Guid.TryParse(decision.Target["Contact:".Length..], out var contactId))
            {
                skipped++;
                continue;
            }

            var actual = prediction.PredictionType switch
            {
                PredictionType.ReplyProbability => await HasReplyAsync(contactId, decision.Timestamp, prediction.HorizonAt, positiveOnly: false, cancellationToken),
                PredictionType.PositiveReplyProbability => await HasReplyAsync(contactId, decision.Timestamp, prediction.HorizonAt, positiveOnly: true, cancellationToken),
                PredictionType.BounceRisk => await HasBounceAsync(contactId, decision.Timestamp, prediction.HorizonAt, cancellationToken),
                // FitAccuracy: nessun criterio deterministico definito per dedurre
                // automaticamente se un FitScore si è rivelato accurato — resta irrisolta finché un
                // task futuro non lo definisce, invece di indovinare una regola qui.
                _ => (bool?)null
            };

            if (actual is null)
            {
                skipped++;
                continue;
            }

            prediction.Resolve(actual.Value);
            resolved++;
        }

        if (resolved > 0)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        logger.LogInformation("Risoluzione predizioni: {Resolved} risolte, {Skipped} saltate (senza contatto derivabile o senza criterio).", resolved, skipped);
        return new PredictionResolverResult(resolved, skipped);
    }

    private async Task<bool> HasReplyAsync(Guid contactId, DateTime from, DateTime to, bool positiveOnly, CancellationToken cancellationToken)
    {
        var query = dbContext.Activities.Where(a =>
            a.ContactId == contactId &&
            (a.Type == ActivityType.EmailRisposta || a.Type == ActivityType.DmRisposta) &&
            a.Timestamp >= from && a.Timestamp <= to);

        if (positiveOnly)
        {
            query = query.Where(a => a.Outcome == ActivityOutcome.Positiva);
        }

        return await query.AnyAsync(cancellationToken);
    }

    private Task<bool> HasBounceAsync(Guid contactId, DateTime from, DateTime to, CancellationToken cancellationToken) =>
        dbContext.Activities.AnyAsync(a =>
            a.ContactId == contactId && a.Type == ActivityType.EmailBounce &&
            a.Timestamp >= from && a.Timestamp <= to,
            cancellationToken);
}
