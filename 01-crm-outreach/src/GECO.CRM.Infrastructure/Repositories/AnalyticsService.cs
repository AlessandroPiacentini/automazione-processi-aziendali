using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GECO.CRM.Infrastructure.Repositories;

/// <summary>
/// Calcola i funnel per canale e il rendimento per template dalle Activity (mai da campi
/// denormalizzati). Dataset piccolo (centinaia di contatti/activity): si
/// materializza in memoria invece di tradurre l'attribuzione "ultimo evento prima di" in SQL.
/// Attribuzione: una risposta/call viene assegnata al canale/template dell'ultimo touch dello stesso
/// contatto avvenuto prima del suo timestamp ("Attribuzione call→template = ultimo
/// EmailInviata.TemplateKey prima della CallFissata" — applicata qui in modo analogo anche a
/// risposte per-template e a call per-canale DM/Email). Fallback a Contact.TemplateVariant quando
/// non c'è nessuna EmailInviata con TemplateKey nella timeline (storico importato senza attività di
/// invio tracciata: senza questo fallback "rendimento per template" resta vuoto).
/// </summary>
public class AnalyticsService(CrmDbContext dbContext) : IAnalyticsService
{
    public async Task<AnalyticsResult> GetAnalyticsAsync(DateTime? from = null, DateTime? to = null, string? segment = null, CancellationToken cancellationToken = default)
    {
        var contactsQuery = dbContext.Contacts.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(segment))
        {
            contactsQuery = contactsQuery.Where(c => c.Segment == segment);
        }
        var contactsById = (await contactsQuery.ToListAsync(cancellationToken)).ToDictionary(c => c.Id);
        var contactIds = contactsById.Keys.ToHashSet();

        var activities = await dbContext.Activities.AsNoTracking().ToListAsync(cancellationToken);
        activities = activities
            .Where(a => contactIds.Contains(a.ContactId))
            .Where(a => !from.HasValue || a.Timestamp >= from.Value)
            .Where(a => !to.HasValue || a.Timestamp <= to.Value)
            .ToList();

        var byContact = activities.GroupBy(a => a.ContactId).ToDictionary(g => g.Key, g => g.OrderBy(a => a.Timestamp).ToList());

        int dmSent = 0, dmReplies = 0, dmPositive = 0, dmReferrals = 0, dmCalls = 0;
        int mailSentEvents = 0, mailContactsReached = 0, mailReplies = 0, mailPositive = 0, mailReferrals = 0, mailCalls = 0;
        var templateStats = new Dictionary<string, TemplateAccumulator>();

        TemplateAccumulator GetTemplate(string key) =>
            templateStats.TryGetValue(key, out var acc) ? acc : templateStats[key] = new TemplateAccumulator();

        foreach (var (contactId, contactActivities) in byContact)
        {
            var dmSendActs = contactActivities.Where(a => a.Type == ActivityType.DmInviato).ToList();
            var dmReplyActs = contactActivities.Where(a => a.Type == ActivityType.DmRisposta).ToList();
            var emailSendActs = contactActivities.Where(a => a.Type == ActivityType.EmailInviata).ToList();
            var emailReplyActs = contactActivities.Where(a => a.Type == ActivityType.EmailRisposta).ToList();
            var callAct = contactActivities.FirstOrDefault(a => a.Type == ActivityType.CallFissata);

            if (dmSendActs.Count > 0) dmSent++;
            if (dmReplyActs.Count > 0) dmReplies++;
            if (dmReplyActs.Any(a => a.Outcome == ActivityOutcome.Positiva)) dmPositive++;
            if (dmReplyActs.Any(a => a.Outcome == ActivityOutcome.Referral)) dmReferrals++;

            mailSentEvents += emailSendActs.Count;
            if (emailSendActs.Count > 0) mailContactsReached++;
            if (emailReplyActs.Count > 0) mailReplies++;
            if (emailReplyActs.Any(a => a.Outcome == ActivityOutcome.Positiva)) mailPositive++;
            if (emailReplyActs.Any(a => a.Outcome == ActivityOutcome.Referral)) mailReferrals++;

            var contactTemplateVariant = contactsById.TryGetValue(contactId, out var contact) ? contact.TemplateVariant : null;

            foreach (var send in emailSendActs)
            {
                var key = send.TemplateKey ?? contactTemplateVariant;
                if (key is not null)
                {
                    GetTemplate(key).Sent++;
                }
            }

            foreach (var reply in emailReplyActs)
            {
                var lastSendBefore = emailSendActs.Where(a => a.TemplateKey is not null && a.Timestamp <= reply.Timestamp).MaxBy(a => a.Timestamp);
                var templateKey = lastSendBefore?.TemplateKey ?? contactTemplateVariant;
                if (templateKey is not null)
                {
                    var acc = GetTemplate(templateKey);
                    acc.RepliedContacts.Add(contactId);
                    if (reply.Outcome == ActivityOutcome.Positiva)
                    {
                        acc.PositiveContacts.Add(contactId);
                    }
                    else if (reply.Outcome == ActivityOutcome.Referral)
                    {
                        acc.ReferralContacts.Add(contactId);
                    }
                }
            }

            if (callAct is not null)
            {
                var lastDmReplyBefore = dmReplyActs.Where(a => a.Timestamp <= callAct.Timestamp).MaxBy(a => a.Timestamp);
                var lastEmailReplyBefore = emailReplyActs.Where(a => a.Timestamp <= callAct.Timestamp).MaxBy(a => a.Timestamp);

                if (lastDmReplyBefore is not null && (lastEmailReplyBefore is null || lastDmReplyBefore.Timestamp >= lastEmailReplyBefore.Timestamp))
                {
                    dmCalls++;
                }
                else if (lastEmailReplyBefore is not null)
                {
                    mailCalls++;
                }

                var lastSendBefore = emailSendActs.Where(a => a.TemplateKey is not null && a.Timestamp <= callAct.Timestamp).MaxBy(a => a.Timestamp);
                var callTemplateKey = lastSendBefore?.TemplateKey ?? contactTemplateVariant;
                if (callTemplateKey is not null)
                {
                    GetTemplate(callTemplateKey).CallContacts.Add(contactId);
                }
            }
        }

        var dmFunnel = new ChannelFunnel(dmSent, null, dmReplies, dmPositive, dmReferrals, dmCalls);
        var mailFunnel = new ChannelFunnel(mailSentEvents, mailContactsReached, mailReplies, mailPositive, mailReferrals, mailCalls);

        var byTemplate = templateStats
            .Select(kv => new TemplatePerformance(
                kv.Key,
                kv.Value.Sent,
                kv.Value.RepliedContacts.Count,
                kv.Value.PositiveContacts.Count,
                kv.Value.ReferralContacts.Count,
                kv.Value.CallContacts.Count,
                kv.Value.Sent == 0 ? 0 : Math.Round((double)kv.Value.RepliedContacts.Count / kv.Value.Sent, 4),
                kv.Value.Sent == 0 ? 0 : Math.Round((double)kv.Value.PositiveContacts.Count / kv.Value.Sent, 4)))
            .OrderByDescending(t => t.Sent)
            .ToList();

        return new AnalyticsResult(dmFunnel, mailFunnel, byTemplate);
    }

    private sealed class TemplateAccumulator
    {
        public int Sent;
        public HashSet<Guid> RepliedContacts { get; } = [];
        public HashSet<Guid> PositiveContacts { get; } = [];
        public HashSet<Guid> ReferralContacts { get; } = [];
        public HashSet<Guid> CallContacts { get; } = [];
    }
}
