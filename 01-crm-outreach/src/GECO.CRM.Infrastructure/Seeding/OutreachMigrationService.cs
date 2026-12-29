using GECO.CRM.Domain.Enums;
using GECO.CRM.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace GECO.CRM.Infrastructure.Seeding;

public sealed record MigrationResult(string Name, int AffectedCount, IReadOnlyList<string> Log);

/// <summary>
/// Migrazioni di manutenzione una-tantum, note per nome ed eseguibili via outreach_run_migration —
/// tutte ri-eseguibili senza effetto se non c'è più nulla da correggere (stesso principio di
/// <see cref="ContactDeduplicationService"/>).
/// </summary>
public class OutreachMigrationService(CrmDbContext dbContext, ILogger<OutreachMigrationService> logger)
{
    private static readonly IReadOnlyDictionary<string, string> TemplateKeyRenames = new Dictionary<string, string>
    {
        ["vertici"] = "cqs-vertici",
        ["operations"] = "cqs-operations",
        ["it"] = "cqs-it"
    };

    public Task<MigrationResult> RunAsync(string name, CancellationToken cancellationToken = default) => name switch
    {
        "reclassify-dm-replies" => ReclassifyDmRepliesAsync(cancellationToken),
        "dedupe-replies" => DedupeRepliesAsync(cancellationToken),
        "normalize-templates" => NormalizeTemplatesAsync(cancellationToken),
        _ => throw new InvalidOperationException($"Migrazione '{name}' non riconosciuta. Valide: reclassify-dm-replies, dedupe-replies, normalize-templates.")
    };

    private async Task<MigrationResult> ReclassifyDmRepliesAsync(CancellationToken cancellationToken)
    {
        var affected = await dbContext.Activities
            .Where(a => a.Type == ActivityType.EmailRisposta && a.Channel == ActivityChannel.LinkedIn)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.Type, ActivityType.DmRisposta), cancellationToken);

        var log = new List<string> { $"{affected} activity EmailRisposta su canale LinkedIn riclassificate come DmRisposta." };
        logger.LogInformation("Migrazione reclassify-dm-replies — {Count} activity riclassificate.", affected);
        return new MigrationResult("reclassify-dm-replies", affected, log);
    }

    /// <summary>Doppioni = stesso contatto + stesso giorno + stesso testo (trim) su una risposta Email o DM — tiene la più vecchia.</summary>
    private async Task<MigrationResult> DedupeRepliesAsync(CancellationToken cancellationToken)
    {
        var replies = await dbContext.Activities
            .Where(a => a.Type == ActivityType.EmailRisposta || a.Type == ActivityType.DmRisposta)
            .Where(a => a.Text != null && a.Text != "")
            .ToListAsync(cancellationToken);

        var log = new List<string>();
        var removed = 0;

        var groups = replies
            .GroupBy(a => (a.ContactId, a.Timestamp.Date, Text: a.Text!.Trim()))
            .Where(g => g.Count() > 1);

        foreach (var group in groups)
        {
            var ordered = group.OrderBy(a => a.Timestamp).ToList();
            var keeper = ordered[0];
            foreach (var duplicate in ordered.Skip(1))
            {
                dbContext.Activities.Remove(duplicate);
                log.Add($"Rimossa {duplicate.Type} duplicata sul contatto {duplicate.ContactId} del {duplicate.Timestamp:yyyy-MM-dd} (tenuta {keeper.Id}, rimossa {duplicate.Id}).");
                removed++;
            }
        }

        if (removed > 0)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        logger.LogInformation("Migrazione dedupe-replies — {Count} activity duplicate rimosse.", removed);
        return new MigrationResult("dedupe-replies", removed, log);
    }

    /// <summary>Rinomina i template legacy corti (vertici/operations/it) nella variante prefissata cqs-* — su Contact, Activity, SendJob e, se non c'è collisione, sull'EmailTemplate stesso.</summary>
    private async Task<MigrationResult> NormalizeTemplatesAsync(CancellationToken cancellationToken)
    {
        var log = new List<string>();
        var affected = 0;

        foreach (var (oldKey, newKey) in TemplateKeyRenames)
        {
            var contactVariantCount = await dbContext.Contacts.Where(c => c.TemplateVariant == oldKey)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.TemplateVariant, newKey), cancellationToken);
            var contactKeyCount = await dbContext.Contacts.Where(c => c.TemplateKey == oldKey)
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.TemplateKey, newKey), cancellationToken);
            var activityCount = await dbContext.Activities.Where(a => a.TemplateKey == oldKey)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.TemplateKey, newKey), cancellationToken);
            var sendJobCount = await dbContext.SendJobs.Where(j => j.TemplateKey == oldKey)
                .ExecuteUpdateAsync(s => s.SetProperty(j => j.TemplateKey, newKey), cancellationToken);

            var rowsUpdated = contactVariantCount + contactKeyCount + activityCount + sendJobCount;
            affected += rowsUpdated;
            if (rowsUpdated > 0)
            {
                log.Add($"'{oldKey}' → '{newKey}': {contactVariantCount} Contact.TemplateVariant, {contactKeyCount} Contact.TemplateKey, {activityCount} Activity.TemplateKey, {sendJobCount} SendJob.TemplateKey.");
            }

            var targetExists = await dbContext.EmailTemplates.AnyAsync(t => t.Key == newKey, cancellationToken);
            if (targetExists)
            {
                var sourceExists = await dbContext.EmailTemplates.AnyAsync(t => t.Key == oldKey, cancellationToken);
                if (sourceExists)
                {
                    log.Add($"ATTENZIONE: template '{oldKey}' non rinominato in '{newKey}' — esiste già un template con quella key (collisione, richiede revisione manuale).");
                }
                continue;
            }

            var templateRenamed = await dbContext.EmailTemplates.Where(t => t.Key == oldKey)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.Key, newKey), cancellationToken);
            if (templateRenamed > 0)
            {
                log.Add($"Template '{oldKey}' rinominato in '{newKey}'.");
                affected += templateRenamed;
            }
        }

        logger.LogInformation("Migrazione normalize-templates — {Count} riferimenti aggiornati.", affected);
        return new MigrationResult("normalize-templates", affected, log);
    }
}
