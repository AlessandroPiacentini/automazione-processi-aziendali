using GECO.CRM.Domain.Enums;

namespace GECO.CRM.Domain.Repositories;

public sealed record AziendaSearchQuery(
    Guid? VerticalId = null,
    AziendaStatus? Status = null,
    int? MinFitScore = null,
    string? SearchText = null,
    int Page = 1,
    int PageSize = 25);
