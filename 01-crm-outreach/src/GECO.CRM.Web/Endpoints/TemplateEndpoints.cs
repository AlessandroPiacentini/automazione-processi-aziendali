using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Web.Contracts;

namespace GECO.CRM.Web.Endpoints;

public static class TemplateEndpoints
{
    public static IEndpointRouteBuilder MapTemplateEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/templates").WithTags("Templates");

        group.MapGet("/", GetTemplates).WithName("GetTemplates");
        group.MapPost("/", CreateTemplate).WithName("CreateTemplate");

        return app;
    }

    private static async Task<IResult> GetTemplates(ITemplateRepository repository, CancellationToken ct)
    {
        var templates = await repository.GetAllAsync(ct);
        return Results.Ok(templates.Select(EmailTemplateDto.FromDomain));
    }

    private static async Task<IResult> CreateTemplate(
        CreateTemplateRequest request,
        ITemplateRepository repository,
        IUnitOfWork unitOfWork,
        CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(request.Key)) errors["key"] = ["Obbligatorio."];
        if (string.IsNullOrWhiteSpace(request.Subject)) errors["subject"] = ["Obbligatorio."];
        if (string.IsNullOrWhiteSpace(request.HtmlBody)) errors["htmlBody"] = ["Obbligatorio."];
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var existing = await repository.GetByKeyAsync(request.Key, ct);
        if (existing is not null)
        {
            return Results.Problem(detail: $"Esiste già un template con key '{request.Key}'.", statusCode: StatusCodes.Status409Conflict);
        }

        var template = EmailTemplate.Create(request.Key, request.Subject, request.HtmlBody, request.Segment ?? string.Empty, request.Variant);
        await repository.AddAsync(template, ct);
        await unitOfWork.SaveChangesAsync(ct);

        return Results.Created($"/api/templates/{template.Key}", EmailTemplateDto.FromDomain(template));
    }
}
