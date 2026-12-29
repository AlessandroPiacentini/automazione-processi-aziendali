using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Web.Contracts;

namespace GECO.CRM.Web.Endpoints;

public static class SendJobEndpoints
{
    public static IEndpointRouteBuilder MapSendJobEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/sendjobs", CreateSendJob).WithName("CreateSendJob").WithTags("SendJobs");
        return app;
    }

    private static async Task<IResult> CreateSendJob(
        CreateSendJobRequest request,
        IContactRepository contactRepository,
        ISendJobQueue queue,
        IUnitOfWork unitOfWork,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.TemplateKey))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["templateKey"] = ["Obbligatorio."] });
        }

        var contact = await contactRepository.GetByIdAsync(request.ContactId, includeActivities: false, ct);
        if (contact is null)
        {
            return Results.Problem(detail: $"Contact {request.ContactId} non trovato.", statusCode: StatusCodes.Status404NotFound);
        }

        if (contact.Unsubscribed)
        {
            return Results.Problem(detail: "Contatto disiscritto: impossibile accodare un invio.", statusCode: StatusCodes.Status409Conflict);
        }

        var job = SendJob.Create(request.ContactId, request.TemplateKey, request.ScheduledAt);
        await queue.EnqueueAsync(job, ct);
        await unitOfWork.SaveChangesAsync(ct);

        return Results.Created($"/api/sendjobs/{job.Id}", SendJobDto.FromDomain(job));
    }
}
