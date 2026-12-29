using System.ComponentModel;
using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Domain.Validation;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace GECO.CRM.Web.Mcp;

[McpServerToolType]
public static class VerticalMcpTools
{
    /// <summary>
    /// createdBy non è un parametro che il chiamante può dichiarare: permetterebbe a un agente di
    /// firmarsi come una persona.
    /// </summary>
    private const string CreatedByAgent = "Agent:MCP";

    [McpServerTool(Name = "outreach_list_verticals"), Description(
        "Elenca i verticali. status omesso -> tutti tranne Archiviato.")]
    public static async Task<IReadOnlyList<McpVerticalDto>> ListVerticals(
        IVerticalRepository repository,
        [Description("Bozza, Attivo, InPausa, Archiviato.")] string? status = null,
        CancellationToken cancellationToken = default)
    {
        var verticals = await repository.ListAsync(includeArchived: true, cancellationToken);

        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<VerticalStatus>(status, true, out var statusValue))
            {
                throw new McpException($"status '{status}' non valido.");
            }
            verticals = verticals.Where(v => v.Status == statusValue).ToList();
        }
        else
        {
            verticals = verticals.Where(v => v.Status != VerticalStatus.Archiviato).ToList();
        }

        return verticals.Select(ToDto).ToList();
    }

    [McpServerTool(Name = "outreach_get_vertical"), Description("Dettaglio di un verticale (per key) + il suo playbook attivo, se esiste.")]
    public static async Task<McpVerticalDetailDto> GetVertical(
        IVerticalRepository verticalRepository,
        IPlaybookRepository playbookRepository,
        string key,
        CancellationToken cancellationToken = default)
    {
        var vertical = await verticalRepository.GetByKeyAsync(NormalizeKey(key), cancellationToken)
            ?? throw new McpException($"Verticale '{key}' non trovato.");
        var playbook = await playbookRepository.GetActivePlaybookAsync(vertical.Id, cancellationToken);

        return new McpVerticalDetailDto(ToDto(vertical), playbook is null ? null : ToDto(playbook));
    }

    [McpServerTool(Name = "outreach_upsert_vertical"), Description(
        "Crea un verticale (se key non esiste) o aggiorna nome/stato di uno esistente. Per creare/aggiornare il playbook usa outreach_save_playbook. " +
        "status=Attivo richiede un playbook che soddisfi i prerequisiti (vedi outreach_validate_playbook); InPausa/Archiviato richiedono pauseReason.")]
    public static async Task<McpVerticalDto> UpsertVertical(
        IVerticalRepository repository,
        IPlaybookRepository playbookRepository,
        IUnitOfWork unitOfWork,
        string key,
        string? name = null,
        [Description("Bozza, Attivo, InPausa, Archiviato.")] string? status = null,
        string? pauseReason = null,
        CancellationToken cancellationToken = default)
    {
        var normalizedKey = NormalizeKey(key);
        var vertical = await repository.GetByKeyAsync(normalizedKey, cancellationToken);

        if (vertical is null)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new McpException("name è obbligatorio per creare un nuovo verticale.");
            }
            vertical = Vertical.Create(normalizedKey, name);
            await repository.AddAsync(vertical, cancellationToken);
        }
        else if (!string.IsNullOrWhiteSpace(name))
        {
            vertical.Rename(name);
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<VerticalStatus>(status, true, out var statusValue))
            {
                throw new McpException($"status '{status}' non valido.");
            }

            try
            {
                switch (statusValue)
                {
                    case VerticalStatus.Attivo:
                        var activePlaybook = await playbookRepository.GetActivePlaybookAsync(vertical.Id, cancellationToken)
                            ?? throw new McpException($"Il verticale '{normalizedKey}' non ha ancora un playbook: usa outreach_save_playbook prima di attivarlo.");
                        vertical.Activate(activePlaybook);
                        break;
                    case VerticalStatus.InPausa:
                        if (string.IsNullOrWhiteSpace(pauseReason))
                        {
                            throw new McpException("pauseReason è obbligatorio per mettere in pausa un verticale.");
                        }
                        vertical.Pause(pauseReason);
                        break;
                    case VerticalStatus.Archiviato:
                        if (string.IsNullOrWhiteSpace(pauseReason))
                        {
                            throw new McpException("pauseReason è obbligatorio per archiviare un verticale.");
                        }
                        vertical.Archive(pauseReason);
                        break;
                    case VerticalStatus.Bozza:
                        throw new McpException("Non è possibile riportare un verticale a Bozza.");
                }
            }
            catch (InvalidOperationException ex)
            {
                throw new McpException(ex.Message, ex);
            }
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ToDto(vertical);
    }

    [McpServerTool(Name = "outreach_get_playbook"), Description("Il playbook di un verticale: una versione specifica, o quella attiva se version è omesso.")]
    public static async Task<McpPlaybookDto> GetPlaybook(
        IVerticalRepository verticalRepository,
        IPlaybookRepository playbookRepository,
        string verticalKey,
        int? version = null,
        CancellationToken cancellationToken = default)
    {
        var vertical = await verticalRepository.GetByKeyAsync(NormalizeKey(verticalKey), cancellationToken)
            ?? throw new McpException($"Verticale '{verticalKey}' non trovato.");

        var playbook = version.HasValue
            ? await playbookRepository.GetVersionAsync(vertical.Id, version.Value, cancellationToken)
            : await playbookRepository.GetActivePlaybookAsync(vertical.Id, cancellationToken);

        return playbook is null
            ? throw new McpException(version.HasValue
                ? $"Versione {version} non trovata per '{verticalKey}'."
                : $"Il verticale '{verticalKey}' non ha ancora un playbook.")
            : ToDto(playbook);
    }

    [McpServerTool(Name = "outreach_save_playbook"), Description(
        "Crea sempre una nuova versione del playbook di un verticale (mai un update in-place): incrementa Version, marca la precedente superseded. " +
        "Non accetta createdBy: il server registra sempre l'autore come agente, non è un parametro che il chiamante possa dichiarare.")]
    public static async Task<McpPlaybookDto> SavePlaybook(
        IVerticalRepository verticalRepository,
        IPlaybookRepository playbookRepository,
        IUnitOfWork unitOfWork,
        string verticalKey,
        string contentJson,
        string changeReason,
        string playbookVersionLabel,
        [Description("Id (Guid) dell'AgentRun/analisi da cui deriva questa proposta, opzionale.")] string? derivedFromRunId = null,
        CancellationToken cancellationToken = default)
    {
        var vertical = await verticalRepository.GetByKeyAsync(NormalizeKey(verticalKey), cancellationToken)
            ?? throw new McpException($"Verticale '{verticalKey}' non trovato.");

        Guid? derivedFromAnalysisId = string.IsNullOrWhiteSpace(derivedFromRunId)
            ? null
            : ParseGuidOrThrow(derivedFromRunId, nameof(derivedFromRunId));

        Playbook playbook;
        try
        {
            var existing = await playbookRepository.GetActivePlaybookAsync(vertical.Id, cancellationToken);
            playbook = existing is null
                ? Playbook.Create(vertical.Id, contentJson, changeReason, CreatedByAgent, playbookVersionLabel)
                : existing.CreateNextVersion(contentJson, changeReason, CreatedByAgent, derivedFromAnalysisId, playbookVersionLabel);
        }
        catch (ArgumentException ex)
        {
            throw new McpException(ex.Message, ex);
        }

        await playbookRepository.AddAsync(playbook, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ToDto(playbook);
    }

    [McpServerTool(Name = "outreach_list_playbook_versions"), Description("Tutte le versioni del playbook di un verticale, dalla più recente alla più vecchia.")]
    public static async Task<IReadOnlyList<McpPlaybookDto>> ListPlaybookVersions(
        IVerticalRepository verticalRepository,
        IPlaybookRepository playbookRepository,
        string verticalKey,
        CancellationToken cancellationToken = default)
    {
        var vertical = await verticalRepository.GetByKeyAsync(NormalizeKey(verticalKey), cancellationToken)
            ?? throw new McpException($"Verticale '{verticalKey}' non trovato.");

        var versions = await playbookRepository.ListVersionsAsync(vertical.Id, cancellationToken);
        return versions.Select(ToDto).ToList();
    }

    [McpServerTool(Name = "outreach_validate_playbook"), Description(
        "Cosa manca prima che il verticale possa passare ad Attivo. Se contentJson è fornito valida quello (bozza non ancora salvata); " +
        "altrimenti valida il playbook attivo del verticale.")]
    public static async Task<McpValidatePlaybookResultDto> ValidatePlaybook(
        IVerticalRepository verticalRepository,
        IPlaybookRepository playbookRepository,
        string verticalKey,
        string? contentJson = null,
        CancellationToken cancellationToken = default)
    {
        var vertical = await verticalRepository.GetByKeyAsync(NormalizeKey(verticalKey), cancellationToken)
            ?? throw new McpException($"Verticale '{verticalKey}' non trovato.");

        var json = contentJson;
        if (string.IsNullOrWhiteSpace(json))
        {
            var active = await playbookRepository.GetActivePlaybookAsync(vertical.Id, cancellationToken);
            json = active?.ContentJson;
        }

        var missing = PlaybookValidator.ValidateForActivation(json);
        return new McpValidatePlaybookResultDto(missing.Count == 0, missing);
    }

    internal static string NormalizeKey(string key) => key.Trim().ToLowerInvariant();

    internal static Guid ParseGuidOrThrow(string value, string paramName) =>
        Guid.TryParse(value, out var id) ? id : throw new McpException($"{paramName} '{value}' non è un Guid valido.");

    internal static McpVerticalDto ToDto(Vertical v) => new(v.Id, v.Key, v.Name, v.Status.ToString(), v.CreatedAt, v.UpdatedAt, v.ActivatedAt, v.PauseReason);

    internal static McpPlaybookDto ToDto(Playbook p) => new(
        p.Id, p.VerticalId, p.Version, p.PreviousVersionId, p.IsSuperseded,
        p.ContentJson, p.ChangeReason, p.VersionLabel, p.CreatedBy, p.CreatedAt, p.DerivedFromAnalysisId);
}
