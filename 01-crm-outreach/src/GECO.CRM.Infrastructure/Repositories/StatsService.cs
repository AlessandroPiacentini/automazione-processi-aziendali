using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Guardrails;
using GECO.CRM.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GECO.CRM.Infrastructure.Repositories;

public class StatsService(CrmDbContext dbContext, GuardrailEvaluator guardrailEvaluator) : IStatsService
{
    public async Task<CampaignStats> GetStatsAsync(CancellationToken cancellationToken = default)
    {
        var totalContacts = await dbContext.Contacts.CountAsync(cancellationToken);

        var byStage = await dbContext.Contacts
            .GroupBy(c => c.Stage)
            .Select(g => new { Stage = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Stage, x => x.Count, cancellationToken);

        var byEmailStatus = await dbContext.Contacts
            .GroupBy(c => c.EmailStatus)
            .Select(g => new { EmailStatus = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.EmailStatus, x => x.Count, cancellationToken);

        var emailsSent = await dbContext.Activities.CountAsync(a => a.Type == ActivityType.EmailInviata, cancellationToken);
        var bounces = await dbContext.Activities.CountAsync(a => a.Type == ActivityType.EmailBounce, cancellationToken);
        var replies = await dbContext.Activities.CountAsync(a => a.Type == ActivityType.EmailRisposta, cancellationToken);

        var bySource = await dbContext.Contacts
            .GroupBy(c => c.Source)
            .Select(g => new { Source = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Source, x => x.Count, cancellationToken);

        // Stessa regola "Da scrivere" della lista Contatti (SavedContactFilter.DaScrivere in
        // ContactRepository) — un solo predicato condiviso (ContactFilters.WhereDaScrivere) perché
        // numero del KPI e lista filtrata devono sempre coincidere.
        var contactsWithEmailNeverSent = await dbContext.Contacts.WhereDaScrivere(dbContext).CountAsync(cancellationToken);
        var quarantinedDomains = await guardrailEvaluator.GetQuarantinedDomainsAsync(DateTime.UtcNow, cancellationToken);

        return new CampaignStats(totalContacts, byStage, byEmailStatus, emailsSent, bounces, replies, bySource, contactsWithEmailNeverSent, quarantinedDomains);
    }
}
