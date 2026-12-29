using GECO.CRM.Domain.Entities;
using GECO.CRM.Infrastructure.Experiments;
using GECO.CRM.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace GECO.CRM.Infrastructure.Seeding;

/// <summary>
/// Backfill una-tantum idempotente: ogni EmailTemplate esistente diventa la sua
/// MessageTemplateVersion v1 in braccio "champion". Rieseguibile senza effetto: agisce solo sui
/// template con ActiveVersionId ancora nullo.
/// </summary>
public class TemplateVersionBackfillService(CrmDbContext dbContext, ILogger<TemplateVersionBackfillService> logger)
{
    public async Task<TemplateVersionBackfillResult> RunAsync(CancellationToken cancellationToken = default)
    {
        var log = new List<string>();

        var templatesNeedingBackfill = await dbContext.EmailTemplates
            .Where(t => t.ActiveVersionId == null)
            .ToListAsync(cancellationToken);

        var created = 0;
        foreach (var template in templatesNeedingBackfill)
        {
            var version = MessageTemplateVersion.Create(
                template.VerticalId, template.Key, version: 1, TemplateVersionService.ChampionArm,
                template.Subject, template.HtmlBody, angleId: null,
                changeReason: "Backfill iniziale — versione champion generata dal template esistente.");
            await dbContext.MessageTemplateVersions.AddAsync(version, cancellationToken);
            template.SetActiveVersion(version.Id);
            created++;

            var line = $"Template '{template.Key}': creata champion v1 ({version.Id}).";
            log.Add(line);
            logger.LogInformation("Backfill template versions — {Line}", line);
        }

        if (created > 0)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return new TemplateVersionBackfillResult(created, log);
    }
}
