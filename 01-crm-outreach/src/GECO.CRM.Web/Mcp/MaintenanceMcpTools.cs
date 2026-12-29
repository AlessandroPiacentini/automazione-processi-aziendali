using System.ComponentModel;
using System.Text;
using System.Text.Json;
using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Seeding;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace GECO.CRM.Web.Mcp;

[McpServerToolType]
public static class MaintenanceMcpTools
{
    [McpServerTool(Name = "outreach_run_migration"), Description(
        "Esegue una migrazione di manutenzione una-tantum nota e riporta l'effetto — ri-eseguibile: se non c'è più " +
        "nulla da correggere non ha effetto. Valide: reclassify-dm-replies (EmailRisposta su canale LinkedIn -> DmRisposta), " +
        "dedupe-replies (stesso contatto+giorno+testo su una risposta), normalize-templates (vertici/operations/it -> cqs-vertici/cqs-operations/cqs-it).")]
    public static async Task<McpMigrationResultDto> RunMigration(
        OutreachMigrationService migrationService,
        string name,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await migrationService.RunAsync(name, cancellationToken);
            return new McpMigrationResultDto(result.Name, result.AffectedCount, result.Log);
        }
        catch (InvalidOperationException ex)
        {
            throw new McpException(ex.Message, ex);
        }
    }

    [McpServerTool(Name = "outreach_export"), Description(
        "Dump completo di contatti e/o activity in JSON o CSV, per backup o analisi esterna. Nessun campo omesso/troncato: " +
        "scorre tutte le pagine internamente, non solo la prima.")]
    public static async Task<McpExportResultDto> Export(
        IContactRepository contactRepository,
        IActivityService activityService,
        [Description("json o csv.")] string format = "json",
        [Description("contacts, activities, o all.")] string include = "all",
        CancellationToken cancellationToken = default)
    {
        var formatValue = format.Trim().ToLowerInvariant();
        if (formatValue is not ("json" or "csv"))
        {
            throw new McpException($"format '{format}' non valido: usa json o csv.");
        }

        var includeValue = include.Trim().ToLowerInvariant();
        if (includeValue is not ("contacts" or "activities" or "all"))
        {
            throw new McpException($"include '{include}' non valido: usa contacts, activities o all.");
        }

        var contacts = includeValue is "contacts" or "all"
            ? await FetchAllContactsAsync(contactRepository, cancellationToken)
            : [];
        var activities = includeValue is "activities" or "all"
            ? await FetchAllActivitiesAsync(activityService, cancellationToken)
            : [];

        var content = formatValue == "json"
            ? BuildJson(contacts, activities, includeValue)
            : BuildCsv(contacts, activities, includeValue);

        return new McpExportResultDto(formatValue, includeValue, contacts.Count, activities.Count, content);
    }

    private static async Task<List<Contact>> FetchAllContactsAsync(IContactRepository repository, CancellationToken cancellationToken)
    {
        var all = new List<Contact>();
        var page = 1;
        const int pageSize = 200;
        while (true)
        {
            var result = await repository.SearchAsync(new ContactSearchQuery(Page: page, PageSize: pageSize), cancellationToken);
            all.AddRange(result.Items);
            if (all.Count >= result.TotalCount || result.Items.Count == 0)
            {
                break;
            }
            page++;
        }
        return all;
    }

    private static async Task<List<Activity>> FetchAllActivitiesAsync(IActivityService activityService, CancellationToken cancellationToken)
    {
        var all = new List<Activity>();
        var page = 1;
        const int pageSize = 200;
        while (true)
        {
            var result = await activityService.SearchAsync(page: page, pageSize: pageSize, cancellationToken: cancellationToken);
            all.AddRange(result.Items);
            if (all.Count >= result.TotalCount || result.Items.Count == 0)
            {
                break;
            }
            page++;
        }
        return all;
    }

    private static string BuildJson(IReadOnlyList<Contact> contacts, IReadOnlyList<Activity> activities, string include)
    {
        object payload = include switch
        {
            "contacts" => new { contacts = contacts.Select(ToContactRow) },
            "activities" => new { activities = activities.Select(ToActivityRow) },
            _ => new { contacts = contacts.Select(ToContactRow), activities = activities.Select(ToActivityRow) }
        };

        return JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true });
    }

    private static string BuildCsv(IReadOnlyList<Contact> contacts, IReadOnlyList<Activity> activities, string include)
    {
        var sb = new StringBuilder();

        if (include is "contacts" or "all")
        {
            sb.AppendLine("Id,Company,FullName,Role,Email,EmailStatus,Stage,Segment,Phone,LinkedInStatus,Owner,Source,TemplateKey,TemplateVariant,Consent,Unsubscribed,CreatedAt,UpdatedAt");
            foreach (var c in contacts)
            {
                sb.AppendLine(string.Join(',', CsvField(c.Id), CsvField(c.Company), CsvField(c.FullName), CsvField(c.Role),
                    CsvField(c.Email), CsvField(c.EmailStatus), CsvField(c.Stage), CsvField(c.Segment), CsvField(c.Phone),
                    CsvField(c.LinkedInStatus), CsvField(c.Owner), CsvField(c.Source), CsvField(c.TemplateKey), CsvField(c.TemplateVariant),
                    CsvField(c.Consent), CsvField(c.Unsubscribed), CsvField(c.CreatedAt), CsvField(c.UpdatedAt)));
            }
        }

        if (include == "all" && activities.Count > 0)
        {
            sb.AppendLine();
        }

        if (include is "activities" or "all")
        {
            sb.AppendLine("Id,ContactId,Type,Channel,Actor,Text,Timestamp,Outcome,TemplateKey,ScheduledAt,CallEsito,BounceType");
            foreach (var a in activities)
            {
                sb.AppendLine(string.Join(',', CsvField(a.Id), CsvField(a.ContactId), CsvField(a.Type), CsvField(a.Channel), CsvField(a.Actor),
                    CsvField(a.Text), CsvField(a.Timestamp), CsvField(a.Outcome), CsvField(a.TemplateKey), CsvField(a.ScheduledAt),
                    CsvField(a.CallEsito), CsvField(a.BounceType)));
            }
        }

        return sb.ToString();
    }

    private static string CsvField(object? value)
    {
        var text = value switch
        {
            null => string.Empty,
            DateTime dt => dt.ToString("O"),
            bool b => b ? "true" : "false",
            _ => value.ToString() ?? string.Empty
        };

        return text.Contains(',') || text.Contains('"') || text.Contains('\n')
            ? $"\"{text.Replace("\"", "\"\"")}\""
            : text;
    }

    private static object ToContactRow(Contact c) => new
    {
        c.Id, c.Company, c.FullName, c.Role, c.Email, EmailStatus = c.EmailStatus.ToString(), Stage = c.Stage.ToString(),
        c.Segment, c.Phone, LinkedInStatus = c.LinkedInStatus.ToString(), c.Owner, Source = c.Source.ToString(),
        c.TemplateKey, c.TemplateVariant, c.Consent, c.Unsubscribed, c.CreatedAt, c.UpdatedAt
    };

    private static object ToActivityRow(Activity a) => new
    {
        a.Id, a.ContactId, Type = a.Type.ToString(), Channel = a.Channel.ToString(), Actor = a.Actor.ToString(),
        a.Text, a.Timestamp, Outcome = a.Outcome?.ToString(), a.TemplateKey, a.ScheduledAt,
        CallEsito = a.CallEsito?.ToString(), BounceType = a.BounceType?.ToString()
    };
}
