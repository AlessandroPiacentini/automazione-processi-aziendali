using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GECO.CRM.Infrastructure.Repositories;

public class ActivityService(CrmDbContext dbContext) : IActivityService
{
    public async Task<IReadOnlyList<Activity>> GetTimelineAsync(Guid contactId, CancellationToken cancellationToken = default)
    {
        return await dbContext.Activities
            .Where(a => a.ContactId == contactId)
            .OrderByDescending(a => a.Timestamp)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Activity>> GetRecentAsync(int maxCount, CancellationToken cancellationToken = default)
    {
        return await dbContext.Activities
            .OrderByDescending(a => a.Timestamp)
            .Take(maxCount)
            .ToListAsync(cancellationToken);
    }

    public async Task<Activity> AddActivityAsync(
        Guid contactId,
        ActivityType type,
        ActivityChannel channel,
        ActivityActor actor,
        string? text = null,
        DateTime? timestamp = null,
        ActivityOutcome? outcome = null,
        string? templateKey = null,
        CallEsito? callEsito = null,
        Guid? decisionId = null,
        CancellationToken cancellationToken = default)
    {
        var contactExists = await dbContext.Contacts.AnyAsync(c => c.Id == contactId, cancellationToken);
        if (!contactExists)
        {
            throw new InvalidOperationException($"Contact {contactId} non trovato.");
        }

        var effectiveTimestamp = timestamp ?? DateTime.UtcNow;

        // Guardia anti-duplicato (percorso MCP/import): un duplicato esatto (stessi ContactId+Type+
        // Channel+Timestamp+Text+TemplateKey) non genera un secondo record — match esatto, non fuzzy,
        // per non bloccare risposte multiple legittime dello stesso contatto che differiscono anche solo
        // nel testo o nell'orario. MailFunnel.Sent/ByTemplate.Sent contano eventi EmailInviata: un invio
        // duplicato li gonfierebbe (Positive/Replies/Calls invece contano contatti distinti, un doppione
        // non li altera).
        var duplicate = await dbContext.Activities.FirstOrDefaultAsync(a =>
            a.ContactId == contactId && a.Type == type && a.Channel == channel &&
            a.Timestamp == effectiveTimestamp && a.Text == text && a.TemplateKey == templateKey,
            cancellationToken);
        if (duplicate is not null)
        {
            return duplicate;
        }

        var activity = Activity.Create(contactId, type, channel, actor, text, effectiveTimestamp, outcome, templateKey, callEsito: callEsito, decisionId: decisionId);
        await dbContext.Activities.AddAsync(activity, cancellationToken);
        return activity;
    }

    public async Task DeleteActivityAsync(Guid activityId, CancellationToken cancellationToken = default)
    {
        var activity = await dbContext.Activities.FirstOrDefaultAsync(a => a.Id == activityId, cancellationToken)
            ?? throw new InvalidOperationException($"Activity {activityId} non trovata.");
        dbContext.Activities.Remove(activity);
    }

    public async Task<Activity> ReclassifyActivityAsync(
        Guid activityId,
        ActivityType? type = null,
        ActivityChannel? channel = null,
        ActivityOutcome? outcome = null,
        string? templateKey = null,
        DateTime? timestamp = null,
        CancellationToken cancellationToken = default)
    {
        var activity = await dbContext.Activities.FirstOrDefaultAsync(a => a.Id == activityId, cancellationToken)
            ?? throw new InvalidOperationException($"Activity {activityId} non trovata.");

        if (type.HasValue) activity.SetType(type.Value);
        if (channel.HasValue) activity.SetChannel(channel.Value);
        if (outcome.HasValue) activity.SetOutcome(outcome.Value);
        if (templateKey is not null) activity.SetTemplateKey(templateKey);
        if (timestamp.HasValue) activity.SetTimestamp(timestamp.Value);

        return activity;
    }

    public async Task<ActivityFeedResult> SearchAsync(
        ActivityType? type = null,
        ActivityActor? actor = null,
        ActivityChannel? channel = null,
        ActivityOutcome? outcome = null,
        DateTime? from = null,
        DateTime? to = null,
        Guid? contactId = null,
        int page = 1,
        int pageSize = 50,
        CancellationToken cancellationToken = default)
    {
        var query = dbContext.Activities.AsQueryable();
        if (type.HasValue) query = query.Where(a => a.Type == type.Value);
        if (actor.HasValue) query = query.Where(a => a.Actor == actor.Value);
        if (channel.HasValue) query = query.Where(a => a.Channel == channel.Value);
        if (outcome.HasValue) query = query.Where(a => a.Outcome == outcome.Value);
        if (from.HasValue) query = query.Where(a => a.Timestamp >= from.Value);
        if (to.HasValue) query = query.Where(a => a.Timestamp <= to.Value);
        if (contactId.HasValue) query = query.Where(a => a.ContactId == contactId.Value);

        var totalCount = await query.CountAsync(cancellationToken);

        var clampedPage = Math.Max(1, page);
        var clampedPageSize = Math.Clamp(pageSize, 1, 200);
        var items = await query
            .OrderByDescending(a => a.Timestamp)
            .Skip((clampedPage - 1) * clampedPageSize)
            .Take(clampedPageSize)
            .ToListAsync(cancellationToken);

        return new ActivityFeedResult(items, totalCount, clampedPage, clampedPageSize);
    }
}
