using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Web.Contracts;

namespace GECO.CRM.Web.Endpoints;

public static class VerticalEndpoints
{
    public static IEndpointRouteBuilder MapVerticalEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/verticals").WithTags("Verticals");

        group.MapGet("/", ListVerticals).WithName("ListVerticals");
        group.MapGet("/{key}", GetVertical).WithName("GetVertical");
        group.MapPost("/", CreateVertical).WithName("CreateVertical");
        group.MapGet("/{key}/playbook", GetPlaybook).WithName("GetPlaybook");
        group.MapPost("/{key}/playbook", SavePlaybook).WithName("SavePlaybook");

        return app;
    }

    private static async Task<IResult> ListVerticals(IVerticalRepository repository, CancellationToken ct, bool includeArchived = false)
    {
        var verticals = await repository.ListAsync(includeArchived, ct);
        return Results.Ok(verticals.Select(VerticalDto.FromDomain).ToList());
    }

    private static async Task<IResult> GetVertical(string key, IVerticalRepository repository, CancellationToken ct)
    {
        var vertical = await repository.GetByKeyAsync(NormalizeKey(key), ct);
        return vertical is null ? Results.NotFound() : Results.Ok(VerticalDto.FromDomain(vertical));
    }

    private static async Task<IResult> CreateVertical(CreateVerticalRequest request, IVerticalRepository repository, IUnitOfWork unitOfWork, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(request.Key)) errors["key"] = ["Obbligatorio."];
        if (string.IsNullOrWhiteSpace(request.Name)) errors["name"] = ["Obbligatorio."];
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var normalizedKey = NormalizeKey(request.Key);
        var existing = await repository.GetByKeyAsync(normalizedKey, ct);
        if (existing is not null)
        {
            return Results.Problem(detail: $"Esiste già un verticale con key '{normalizedKey}'.", statusCode: StatusCodes.Status409Conflict);
        }

        var vertical = Vertical.Create(request.Key, request.Name);
        await repository.AddAsync(vertical, ct);
        await unitOfWork.SaveChangesAsync(ct);

        return Results.Created($"/api/verticals/{vertical.Key}", VerticalDto.FromDomain(vertical));
    }

    private static async Task<IResult> GetPlaybook(
        string key, IVerticalRepository verticalRepository, IPlaybookRepository playbookRepository, CancellationToken ct, int? version = null)
    {
        var vertical = await verticalRepository.GetByKeyAsync(NormalizeKey(key), ct);
        if (vertical is null)
        {
            return Results.NotFound();
        }

        var playbook = version.HasValue
            ? await playbookRepository.GetVersionAsync(vertical.Id, version.Value, ct)
            : await playbookRepository.GetActivePlaybookAsync(vertical.Id, ct);

        return playbook is null ? Results.NotFound() : Results.Ok(PlaybookDto.FromDomain(playbook));
    }

    private static async Task<IResult> SavePlaybook(
        string key, SavePlaybookRequest request,
        IVerticalRepository verticalRepository, IPlaybookRepository playbookRepository, IUnitOfWork unitOfWork, CancellationToken ct)
    {
        var vertical = await verticalRepository.GetByKeyAsync(NormalizeKey(key), ct);
        if (vertical is null)
        {
            return Results.NotFound();
        }

        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(request.ContentJson)) errors["contentJson"] = ["Obbligatorio."];
        if (string.IsNullOrWhiteSpace(request.ChangeReason)) errors["changeReason"] = ["Obbligatorio."];
        if (string.IsNullOrWhiteSpace(request.VersionLabel)) errors["versionLabel"] = ["Obbligatorio."];
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var createdBy = string.IsNullOrWhiteSpace(request.CreatedBy) ? "Alessandro" : request.CreatedBy;

        var existing = await playbookRepository.GetActivePlaybookAsync(vertical.Id, ct);
        var playbook = existing is null
            ? Playbook.Create(vertical.Id, request.ContentJson, request.ChangeReason, createdBy, request.VersionLabel)
            : existing.CreateNextVersion(request.ContentJson, request.ChangeReason, createdBy, request.DerivedFromAnalysisId, request.VersionLabel);

        await playbookRepository.AddAsync(playbook, ct);
        await unitOfWork.SaveChangesAsync(ct);

        return Results.Created($"/api/verticals/{vertical.Key}/playbook?version={playbook.Version}", PlaybookDto.FromDomain(playbook));
    }

    private static string NormalizeKey(string key) => key.Trim().ToLowerInvariant();
}
