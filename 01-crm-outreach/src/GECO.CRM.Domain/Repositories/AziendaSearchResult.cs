using GECO.CRM.Domain.Entities;

namespace GECO.CRM.Domain.Repositories;

public sealed record AziendaSearchResult(IReadOnlyList<Azienda> Items, int TotalCount, int Page, int PageSize);
