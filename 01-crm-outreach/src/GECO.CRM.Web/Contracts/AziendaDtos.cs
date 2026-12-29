using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;

namespace GECO.CRM.Web.Contracts;

public sealed record AziendaDto(
    Guid Id, Guid VerticalId, string Name, string NameNormalized, string? PartitaIva, string? Website,
    string? EmailDomain, string? City, string? Province, int? Employees, decimal? Revenue,
    int FitScore, string? FitReason, AziendaStatus Status, string? DiscardReason,
    string SourceName, string? SourceUrl, DateTime CreatedAt, DateTime UpdatedAt)
{
    public static AziendaDto FromDomain(Azienda a) => new(
        a.Id, a.VerticalId, a.Name, a.NameNormalized, a.PartitaIva, a.Website, a.EmailDomain, a.City, a.Province,
        a.Employees, a.Revenue, a.FitScore, a.FitReason, a.Status, a.DiscardReason, a.SourceName, a.SourceUrl,
        a.CreatedAt, a.UpdatedAt);
}

public sealed record CreateAziendaRequest(
    Guid VerticalId, string Name, string SourceName, string? SourceUrl,
    string? City, string? Province, string? Website, string? PartitaIva, int? Employees, decimal? Revenue);

/// <summary>
/// PATCH: solo i campi presenti vengono applicati. Le tre azioni di stato (Qualify/Discard/MarkAsClient)
/// sono mutuamente esclusive nella stessa chiamata — vengono valutate in quest'ordine di priorità.
/// </summary>
public sealed record UpdateAziendaRequest(
    string? Name,
    string? Website, string? City, string? Province, string? PartitaIva, int? Employees, decimal? Revenue, string? SourceUrl,
    int? QualifyFitScore, string? QualifyReason,
    string? DiscardReason,
    bool? MarkAsClient);
