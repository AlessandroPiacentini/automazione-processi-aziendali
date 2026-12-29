using GECO.CRM.Domain.Repositories;
using GECO.CRM.Web.Contracts;

namespace GECO.CRM.Web.Endpoints;

public static class StatsEndpoints
{
    public static IEndpointRouteBuilder MapStatsEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/stats", GetStats).WithName("GetStats").WithTags("Stats");
        return app;
    }

    private static async Task<IResult> GetStats(IStatsService statsService, CancellationToken ct)
    {
        var stats = await statsService.GetStatsAsync(ct);
        return Results.Ok(CampaignStatsDto.FromDomain(stats));
    }
}
