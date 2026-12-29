using System.Text.RegularExpressions;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Infrastructure.Mailing;
using GECO.CRM.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace GECO.CRM.Infrastructure.Seeding;

/// <summary>
/// Backfill una-tantum (ri-eseguibile senza duplicare — agisce solo su righe con campo ancora
/// nullo) per i dati importati prima dell'introduzione di Activity.TemplateKey/Outcome: estrae
/// TemplateKey dal testo legacy "Template: X" di EmailInviata, e propone un Outcome per le risposte
/// esistenti via euristica. Ogni assegnazione viene loggata per revisione manuale.
/// </summary>
public partial class ActivityBackfillService(CrmDbContext dbContext, ILogger<ActivityBackfillService> logger)
{
    public async Task<ActivityBackfillResult> RunAsync(CancellationToken cancellationToken = default)
    {
        var assignments = new List<string>();

        var pendingTemplateKey = await dbContext.Activities
            .Where(a => a.Type == ActivityType.EmailInviata && a.TemplateKey == null)
            .ToListAsync(cancellationToken);

        int templateKeysBackfilled = 0;
        foreach (var activity in pendingTemplateKey)
        {
            var match = LegacyTemplateTextRegex().Match(activity.Text ?? string.Empty);
            if (!match.Success)
            {
                continue;
            }

            var templateKey = match.Groups[1].Value.Trim();
            activity.SetTemplateKey(templateKey);
            templateKeysBackfilled++;

            var line = $"Activity {activity.Id} (contatto {activity.ContactId}): TemplateKey='{templateKey}'";
            assignments.Add(line);
            logger.LogInformation("Backfill TemplateKey — {Line}", line);
        }

        var pendingOutcome = await dbContext.Activities
            .Where(a => (a.Type == ActivityType.EmailRisposta || a.Type == ActivityType.DmRisposta) && a.Outcome == null)
            .ToListAsync(cancellationToken);

        int outcomesBackfilled = 0;
        foreach (var activity in pendingOutcome)
        {
            var outcome = ReplyOutcomeClassifier.Classify(activity.Text);
            if (outcome is null)
            {
                continue;
            }

            activity.SetOutcome(outcome.Value);
            outcomesBackfilled++;

            var line = $"Activity {activity.Id} (contatto {activity.ContactId}): Outcome='{outcome}' (euristica su testo — rivedere a mano)";
            assignments.Add(line);
            logger.LogInformation("Backfill Outcome — {Line}", line);
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        return new ActivityBackfillResult(templateKeysBackfilled, outcomesBackfilled, assignments);
    }

    [GeneratedRegex("^Template:\\s*(.+)$")]
    private static partial Regex LegacyTemplateTextRegex();
}
