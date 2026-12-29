using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Web.Contracts;

namespace GECO.CRM.Web.Endpoints;

public static class AziendaEndpoints
{
    public static IEndpointRouteBuilder MapAziendaEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/aziende").WithTags("Aziende");

        group.MapGet("/", SearchAziende).WithName("SearchAziende");
        group.MapGet("/{id:guid}", GetAzienda).WithName("GetAzienda");
        group.MapPost("/", CreateAzienda).WithName("CreateAzienda");
        group.MapPatch("/{id:guid}", UpdateAzienda).WithName("UpdateAzienda");

        return app;
    }

    private static async Task<IResult> SearchAziende(
        IAziendaRepository repository,
        CancellationToken ct,
        Guid? verticalId = null,
        AziendaStatus? status = null,
        int? minFitScore = null,
        string? q = null,
        int page = 1,
        int pageSize = 25)
    {
        var query = new AziendaSearchQuery(verticalId, status, minFitScore, q, page, pageSize);
        var result = await repository.SearchAsync(query, ct);
        return Results.Ok(new PagedResult<AziendaDto>(result.Items.Select(AziendaDto.FromDomain).ToList(), result.TotalCount, result.Page, result.PageSize));
    }

    private static async Task<IResult> GetAzienda(Guid id, IAziendaRepository repository, CancellationToken ct)
    {
        var azienda = await repository.GetByIdAsync(id, ct);
        return azienda is null ? Results.NotFound() : Results.Ok(AziendaDto.FromDomain(azienda));
    }

    private static async Task<IResult> CreateAzienda(
        CreateAziendaRequest request, IAziendaRepository repository, IVerticalRepository verticalRepository, IUnitOfWork unitOfWork, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(request.Name)) errors["name"] = ["Obbligatorio."];
        if (string.IsNullOrWhiteSpace(request.SourceName)) errors["sourceName"] = ["Obbligatorio."];
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var vertical = await verticalRepository.GetByIdAsync(request.VerticalId, ct);
        if (vertical is null)
        {
            return Results.Problem(detail: $"Verticale {request.VerticalId} non trovato.", statusCode: StatusCodes.Status404NotFound);
        }

        var azienda = Azienda.Create(
            request.VerticalId, request.Name, request.SourceName, request.SourceUrl,
            request.City, request.Province, request.Website, request.PartitaIva, request.Employees, request.Revenue);
        await repository.AddAsync(azienda, ct);
        await unitOfWork.SaveChangesAsync(ct);

        return Results.Created($"/api/aziende/{azienda.Id}", AziendaDto.FromDomain(azienda));
    }

    private static async Task<IResult> UpdateAzienda(Guid id, UpdateAziendaRequest request, IAziendaRepository repository, IUnitOfWork unitOfWork, CancellationToken ct)
    {
        var azienda = await repository.GetByIdAsync(id, ct);
        if (azienda is null)
        {
            return Results.NotFound();
        }

        if (request.Name is not null)
        {
            azienda.Rename(request.Name);
        }

        if (request.QualifyFitScore.HasValue)
        {
            if (string.IsNullOrWhiteSpace(request.QualifyReason))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["qualifyReason"] = ["Obbligatoria per qualificare."] });
            }
            try
            {
                azienda.Qualify(request.QualifyFitScore.Value, request.QualifyReason);
            }
            catch (ArgumentOutOfRangeException ex)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["qualifyFitScore"] = [ex.Message] });
            }
        }
        else if (request.DiscardReason is not null)
        {
            azienda.Discard(request.DiscardReason);
        }
        else if (request.MarkAsClient == true)
        {
            azienda.MarkAsClient();
        }

        azienda.UpdateDetails(request.Website, request.City, request.Province, request.PartitaIva, request.Employees, request.Revenue, request.SourceUrl);

        await unitOfWork.SaveChangesAsync(ct);
        return Results.Ok(AziendaDto.FromDomain(azienda));
    }
}
