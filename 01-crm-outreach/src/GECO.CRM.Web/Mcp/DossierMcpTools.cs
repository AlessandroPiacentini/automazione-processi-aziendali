using System.ComponentModel;
using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Sourcing;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace GECO.CRM.Web.Mcp;

/// <summary>La superficie di comando del dossier (versionato come il playbook, mai in-place).</summary>
[McpServerToolType]
public static class DossierMcpTools
{
    [McpServerTool(Name = "outreach_save_dossier"), Description(
        "Salva un dossier — crea la v1 o versiona quello esistente (mai in-place). invalidatesThesis=true apre automaticamente un'Escalation e scarta l'azienda. " +
        "depth=Completo su un contatto non ancora a Risposto viene rifiutato dal playbook del verticale (soglie.dossier_completo_solo_dopo_risposta, default true) — " +
        "costo indicativo da passare a outreach_complete_run: 1 unità Leggero, 5 Medio, 20 Completo.")]
    public static async Task<McpDossierDto> SaveDossier(
        DossierService dossierService,
        string aziendaId,
        string? contactId = null,
        [Description("Leggero, Medio, Completo.")] string depth = "Medio",
        string contentJson = "",
        string sourcesJson = "",
        double confidence = 0.5,
        bool invalidatesThesis = false,
        CancellationToken cancellationToken = default)
    {
        var aziendaGuid = ParseGuidOrThrow(aziendaId, nameof(aziendaId));
        Guid? contactGuid = string.IsNullOrWhiteSpace(contactId) ? null : ParseGuidOrThrow(contactId, nameof(contactId));

        if (!Enum.TryParse<DossierDepth>(depth, true, out var depthValue))
        {
            throw new McpException($"depth '{depth}' non valido.");
        }

        try
        {
            var dossier = await dossierService.SaveDossierAsync(aziendaGuid, contactGuid, depthValue, contentJson, sourcesJson, confidence, invalidatesThesis, cancellationToken);
            return ToDto(dossier);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new McpException(ex.Message, ex);
        }
    }

    [McpServerTool(Name = "outreach_get_dossier"), Description("Il dossier attivo (versione non superseded) di un'azienda o di un contatto specifico.")]
    public static async Task<McpDossierDto?> GetDossier(
        IDossierRepository dossierRepository,
        string aziendaId,
        string? contactId = null,
        CancellationToken cancellationToken = default)
    {
        var aziendaGuid = ParseGuidOrThrow(aziendaId, nameof(aziendaId));
        Guid? contactGuid = string.IsNullOrWhiteSpace(contactId) ? null : ParseGuidOrThrow(contactId, nameof(contactId));

        var dossier = await dossierRepository.GetActiveAsync(aziendaGuid, contactGuid, cancellationToken);
        return dossier is null ? null : ToDto(dossier);
    }

    [McpServerTool(Name = "outreach_list_expiring_dossiers"), Description("Dossier attivi con scadenza entro daysAhead giorni (badge \"in scadenza\").")]
    public static async Task<IReadOnlyList<McpDossierDto>> ListExpiringDossiers(
        IDossierRepository dossierRepository,
        int daysAhead = 30,
        CancellationToken cancellationToken = default)
    {
        var dossiers = await dossierRepository.GetExpiringAsync(daysAhead, cancellationToken);
        return dossiers.Select(ToDto).ToList();
    }

    private static Guid ParseGuidOrThrow(string value, string paramName) =>
        Guid.TryParse(value, out var id) ? id : throw new McpException($"{paramName} '{value}' non è un Guid valido.");

    private static McpDossierDto ToDto(Dossier d) => new(
        d.Id, d.AziendaId, d.ContactId, d.Version, d.IsSuperseded, d.Depth.ToString(),
        d.ContentJson, d.SourcesJson, d.Confidence, d.InvalidatesThesis, d.CreatedAt, d.ExpiresAt);
}
