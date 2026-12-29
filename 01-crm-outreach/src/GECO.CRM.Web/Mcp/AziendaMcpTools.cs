using System.ComponentModel;
using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Normalization;
using GECO.CRM.Domain.Repositories;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace GECO.CRM.Web.Mcp;

[McpServerToolType]
public static class AziendaMcpTools
{
    [McpServerTool(Name = "outreach_search_aziende"), Description(
        "Cerca/filtra le aziende per verticale, stato, fit score minimo o testo libero sul nome. Paginato.")]
    public static async Task<McpAziendaSearchResultDto> SearchAziende(
        IAziendaRepository repository,
        IVerticalRepository verticalRepository,
        [Description("Chiave del verticale (es. 'cqs'). Omesso -> tutti i verticali.")] string? verticalKey = null,
        [Description("Candidata, Qualificata, InLavorazione, Scartata, Cliente.")] string? status = null,
        int? minFitScore = null,
        [Description("Testo libero, cerca nel nome azienda.")] string? q = null,
        int page = 1,
        int pageSize = 25,
        CancellationToken cancellationToken = default)
    {
        Guid? verticalId = null;
        if (!string.IsNullOrWhiteSpace(verticalKey))
        {
            var vertical = await verticalRepository.GetByKeyAsync(VerticalMcpTools.NormalizeKey(verticalKey), cancellationToken)
                ?? throw new McpException($"Verticale '{verticalKey}' non trovato.");
            verticalId = vertical.Id;
        }

        AziendaStatus? statusValue = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<AziendaStatus>(status, true, out var parsed))
            {
                throw new McpException($"status '{status}' non valido.");
            }
            statusValue = parsed;
        }

        var query = new AziendaSearchQuery(verticalId, statusValue, minFitScore, q, page, pageSize);
        var result = await repository.SearchAsync(query, cancellationToken);

        return new McpAziendaSearchResultDto(result.TotalCount, result.Page, result.PageSize, result.Items.Select(ToDto).ToList());
    }

    [McpServerTool(Name = "outreach_get_azienda"), Description("Dettaglio di un'azienda + i contatti collegati.")]
    public static async Task<McpAziendaDetailDto> GetAzienda(
        IAziendaRepository repository,
        IContactRepository contactRepository,
        string aziendaId,
        CancellationToken cancellationToken = default)
    {
        var id = ParseGuidOrThrow(aziendaId, nameof(aziendaId));
        var azienda = await repository.GetByIdAsync(id, cancellationToken)
            ?? throw new McpException($"Azienda {aziendaId} non trovata.");

        var contacts = await contactRepository.SearchAsync(new ContactSearchQuery(AziendaId: id, PageSize: 200), cancellationToken);

        return new McpAziendaDetailDto(ToDto(azienda), contacts.Items.Select(ContactMcpTools.ToSummary).ToList());
    }

    [McpServerTool(Name = "outreach_upsert_azienda"), Description(
        "Crea un'azienda o aggiorna una esistente. Se aziendaId è omesso, il dedup avviene prima su partitaIva poi su nome normalizzato dentro il " +
        "verticale: se trova un match esistente lo aggiorna e lo segnala (created=false) invece di crearne un duplicato.")]
    public static async Task<McpUpsertAziendaResultDto> UpsertAzienda(
        IAziendaRepository repository,
        IVerticalRepository verticalRepository,
        IUnitOfWork unitOfWork,
        [Description("Id dell'azienda da aggiornare, opzionale. Se omesso, il dedup avviene su partitaIva/nome.")] string? aziendaId = null,
        [Description("Chiave del verticale — obbligatoria per creare, ignorata se aziendaId è fornito.")] string? verticalKey = null,
        [Description("Obbligatorio per creare.")] string? name = null,
        [Description("Fonte del dato (es. 'LinkedIn', 'Registro imprese') — obbligatoria per creare.")] string? sourceName = null,
        string? sourceUrl = null,
        string? city = null,
        string? province = null,
        string? website = null,
        string? partitaIva = null,
        int? employees = null,
        decimal? revenue = null,
        CancellationToken cancellationToken = default)
    {
        Azienda? azienda = null;
        var created = false;

        if (!string.IsNullOrWhiteSpace(aziendaId))
        {
            azienda = await repository.GetByIdAsync(ParseGuidOrThrow(aziendaId, nameof(aziendaId)), cancellationToken)
                ?? throw new McpException($"Azienda {aziendaId} non trovata.");
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(partitaIva))
            {
                azienda = await repository.FindByPartitaIvaAsync(partitaIva, cancellationToken);
            }

            if (azienda is null && !string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(verticalKey))
            {
                var verticalForLookup = await verticalRepository.GetByKeyAsync(VerticalMcpTools.NormalizeKey(verticalKey), cancellationToken);
                if (verticalForLookup is not null)
                {
                    azienda = await repository.FindByNormalizedNameAsync(verticalForLookup.Id, CompanyNameNormalizer.Normalize(name), cancellationToken);
                }
            }
        }

        if (azienda is null)
        {
            if (string.IsNullOrWhiteSpace(verticalKey))
            {
                throw new McpException("verticalKey è obbligatorio per creare una nuova azienda.");
            }
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new McpException("name è obbligatorio per creare una nuova azienda.");
            }
            if (string.IsNullOrWhiteSpace(sourceName))
            {
                throw new McpException("sourceName è obbligatorio per creare una nuova azienda.");
            }

            var vertical = await verticalRepository.GetByKeyAsync(VerticalMcpTools.NormalizeKey(verticalKey), cancellationToken)
                ?? throw new McpException($"Verticale '{verticalKey}' non trovato.");

            azienda = Azienda.Create(vertical.Id, name, sourceName, sourceUrl, city, province, website, partitaIva, employees, revenue);
            await repository.AddAsync(azienda, cancellationToken);
            created = true;
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(name))
            {
                azienda.Rename(name);
            }
            azienda.UpdateDetails(website, city, province, partitaIva, employees, revenue, sourceUrl);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return new McpUpsertAziendaResultDto(ToDto(azienda), created);
    }

    [McpServerTool(Name = "outreach_qualify_azienda"), Description("Assegna il FitScore (0-100) e la motivazione — passa Status a Qualificata.")]
    public static async Task<McpAziendaDto> QualifyAzienda(
        IAziendaRepository repository,
        IUnitOfWork unitOfWork,
        string aziendaId,
        int fitScore,
        string fitReason,
        CancellationToken cancellationToken = default)
    {
        var azienda = await repository.GetByIdAsync(ParseGuidOrThrow(aziendaId, nameof(aziendaId)), cancellationToken)
            ?? throw new McpException($"Azienda {aziendaId} non trovata.");

        try
        {
            azienda.Qualify(fitScore, fitReason);
        }
        catch (ArgumentException ex)
        {
            throw new McpException(ex.Message, ex);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ToDto(azienda);
    }

    [McpServerTool(Name = "outreach_discard_azienda"), Description(
        "Scarta un'azienda con un motivo (obbligatorio) — evita che il Sourcer la ripeschi in un giro futuro.")]
    public static async Task<McpAziendaDto> DiscardAzienda(
        IAziendaRepository repository,
        IUnitOfWork unitOfWork,
        string aziendaId,
        string reason,
        CancellationToken cancellationToken = default)
    {
        var azienda = await repository.GetByIdAsync(ParseGuidOrThrow(aziendaId, nameof(aziendaId)), cancellationToken)
            ?? throw new McpException($"Azienda {aziendaId} non trovata.");

        try
        {
            azienda.Discard(reason);
        }
        catch (ArgumentException ex)
        {
            throw new McpException(ex.Message, ex);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ToDto(azienda);
    }

    [McpServerTool(Name = "outreach_link_contact_azienda"), Description(
        "Collega un contatto esistente a un'azienda esistente — Contact.Company si allinea al nome dell'azienda.")]
    public static async Task<McpContactDetailDto> LinkContactAzienda(
        IContactRepository contactRepository,
        IAziendaRepository aziendaRepository,
        IUnitOfWork unitOfWork,
        string contactId,
        string aziendaId,
        CancellationToken cancellationToken = default)
    {
        var contact = await contactRepository.GetByIdAsync(ParseGuidOrThrow(contactId, nameof(contactId)), includeActivities: true, cancellationToken)
            ?? throw new McpException($"Contatto {contactId} non trovato.");
        var azienda = await aziendaRepository.GetByIdAsync(ParseGuidOrThrow(aziendaId, nameof(aziendaId)), cancellationToken)
            ?? throw new McpException($"Azienda {aziendaId} non trovata.");

        contact.AssignToAzienda(azienda.Id, azienda.Name);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return ContactMcpTools.ToDetail(contact);
    }

    private static Guid ParseGuidOrThrow(string value, string paramName) =>
        Guid.TryParse(value, out var id) ? id : throw new McpException($"{paramName} '{value}' non è un Guid valido.");

    internal static McpAziendaDto ToDto(Azienda a) => new(
        a.Id, a.VerticalId, a.Name, a.NameNormalized, a.PartitaIva, a.Website, a.EmailDomain, a.City, a.Province,
        a.Employees, a.Revenue, a.FitScore, a.FitReason, a.Status.ToString(), a.DiscardReason,
        a.SourceName, a.SourceUrl, a.CreatedAt, a.UpdatedAt);
}
