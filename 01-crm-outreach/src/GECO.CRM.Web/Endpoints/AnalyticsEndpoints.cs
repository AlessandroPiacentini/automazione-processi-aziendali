using GECO.CRM.Domain.Repositories;
using GECO.CRM.Web.Contracts;

namespace GECO.CRM.Web.Endpoints;

public static class AnalyticsEndpoints
{
    public static IEndpointRouteBuilder MapAnalyticsEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/analytics", GetAnalytics).WithName("GetAnalytics").WithTags("Analytics");
        return app;
    }

    private static async Task<IResult> GetAnalytics(
        IAnalyticsService analyticsService,
        CancellationToken ct,
        DateTime? from = null,
        DateTime? to = null,
        string? segment = null)
    {
        var result = await analyticsService.GetAnalyticsAsync(from, to, segment, ct);
        return Results.Ok(AnalyticsDto.FromDomain(result));
    }
}
