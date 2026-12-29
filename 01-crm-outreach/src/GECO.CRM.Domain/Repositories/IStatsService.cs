namespace GECO.CRM.Domain.Repositories;

/// <summary>Contatori pipeline/deliverability per la dashboard e per GET /api/stats.</summary>
public interface IStatsService
{
    Task<CampaignStats> GetStatsAsync(CancellationToken cancellationToken = default);
}
