namespace GECO.CRM.Domain.Repositories;

/// <summary>Funnel per canale (DM/Email) e rendimento per template — derivati da Activity, mai da campi denormalizzati.</summary>
public interface IAnalyticsService
{
    Task<AnalyticsResult> GetAnalyticsAsync(DateTime? from = null, DateTime? to = null, string? segment = null, CancellationToken cancellationToken = default);
}
