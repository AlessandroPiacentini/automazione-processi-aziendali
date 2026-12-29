using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Web.Contracts;

namespace GECO.CRM.Web.Endpoints;

public static class ContactEndpoints
{
    public static IEndpointRouteBuilder MapContactEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/contacts").WithTags("Contacts");

        group.MapGet("/", SearchContacts).WithName("SearchContacts");
        group.MapGet("/{id:guid}", GetContact).WithName("GetContact");
        group.MapPost("/", CreateContact).WithName("CreateContact");
        group.MapPatch("/{id:guid}", UpdateContact).WithName("UpdateContact");
        group.MapPost("/{id:guid}/activities", AddActivity).WithName("AddContactActivity");
        group.MapPost("/{id:guid}/call-outcome", RecordCallOutcome).WithName("RecordCallOutcome");
        group.MapPost("/{id:guid}/reply", RecordReply).WithName("RecordReply");
        group.MapPost("/{id:guid}/call", RecordCall).WithName("RecordCall");

        return app;
    }

    private static async Task<IResult> SearchContacts(
        IContactRepository repository,
        Stage? stage,
        string? segment,
        EmailStatus? emailStatus,
        string? q,
        CancellationToken ct,
        int page = 1,
        int pageSize = 25,
        LinkedInStatus? linkedInStatus = null,
        ContactSource? source = null,
        string? owner = null)
    {
        var query = new ContactSearchQuery(stage, segment, emailStatus, q, page, pageSize, linkedInStatus, source, owner);
        var result = await repository.SearchAsync(query, ct);
        return Results.Ok(new PagedResult<ContactListItemDto>(
            result.Items.Select(ContactListItemDto.FromDomain).ToList(),
            result.TotalCount, result.Page, result.PageSize));
    }

    private static async Task<IResult> GetContact(Guid id, IContactRepository repository, CancellationToken ct)
    {
        var contact = await repository.GetByIdAsync(id, includeActivities: true, ct);
        return contact is null ? Results.NotFound() : Results.Ok(ContactDetailDto.FromDomain(contact));
    }

    private static async Task<IResult> CreateContact(
        CreateContactRequest request,
        IContactRepository repository,
        IUnitOfWork unitOfWork,
        CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(request.FullName))
        {
            errors["fullName"] = ["Obbligatorio."];
        }
        if (request.Source is null)
        {
            errors["source"] = ["Obbligatorio."];
        }
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var contact = Contact.Create(request.Company, request.FullName, request.Role, request.Segment, request.Source!.Value, request.Owner ?? "Alessandro");

        if (!string.IsNullOrWhiteSpace(request.Phone))
        {
            contact.Phone = request.Phone;
        }

        if (!string.IsNullOrWhiteSpace(request.Email))
        {
            contact.UpdateEmail(request.Email, request.EmailSource ?? EmailSource.Manuale);
        }

        await repository.AddAsync(contact, ct);
        await unitOfWork.SaveChangesAsync(ct);

        return Results.Created($"/api/contacts/{contact.Id}", ContactDetailDto.FromDomain(contact));
    }

    private static async Task<IResult> UpdateContact(
        Guid id,
        UpdateContactRequest request,
        IContactRepository repository,
        IUnitOfWork unitOfWork,
        CancellationToken ct)
    {
        var contact = await repository.GetByIdAsync(id, includeActivities: true, ct);
        if (contact is null)
        {
            return Results.NotFound();
        }

        if (request.FullName is not null)
        {
            if (string.IsNullOrWhiteSpace(request.FullName))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["fullName"] = ["Non può essere vuoto."] });
            }
            contact.FullName = request.FullName;
        }

        if (request.Company is not null) contact.Company = request.Company;
        if (request.Role is not null) contact.Role = request.Role;
        if (request.Phone is not null) contact.Phone = request.Phone;
        if (request.Segment is not null) contact.Segment = request.Segment;
        if (request.LinkedInUrl is not null) contact.LinkedInUrl = request.LinkedInUrl;
        if (request.Owner is not null) contact.Owner = request.Owner;
        if (request.TemplateKey is not null) contact.TemplateKey = request.TemplateKey;
        if (request.TemplateVariant is not null) contact.TemplateVariant = request.TemplateVariant;
        if (request.Consent.HasValue) contact.Consent = request.Consent.Value;
        if (request.Stage.HasValue) contact.SetStage(request.Stage.Value);
        if (request.EmailStatus.HasValue) contact.SetEmailStatus(request.EmailStatus.Value);
        if (request.Email is not null)
        {
            contact.UpdateEmail(request.Email, request.EmailSource ?? contact.EmailSource ?? EmailSource.Manuale);
        }

        await unitOfWork.SaveChangesAsync(ct);
        return Results.Ok(ContactDetailDto.FromDomain(contact));
    }

    private static async Task<IResult> AddActivity(
        Guid id,
        AddActivityRequest request,
        IActivityService activityService,
        IUnitOfWork unitOfWork,
        CancellationToken ct)
    {
        try
        {
            var activity = await activityService.AddActivityAsync(id, request.Type, request.Channel, request.Actor, request.Text, cancellationToken: ct);
            await unitOfWork.SaveChangesAsync(ct);
            return Results.Created($"/api/contacts/{id}/activities/{activity.Id}", ActivityDto.FromDomain(activity));
        }
        catch (InvalidOperationException)
        {
            return Results.NotFound();
        }
    }

    private static async Task<IResult> RecordCallOutcome(
        Guid id,
        RecordCallOutcomeRequest request,
        IContactRepository repository,
        IUnitOfWork unitOfWork,
        CancellationToken ct)
    {
        if (request.Outcome != Stage.Vinto && request.Outcome != Stage.Perso)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["outcome"] = ["Deve essere Vinto o Perso."] });
        }
        if (string.IsNullOrWhiteSpace(request.Note))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["note"] = ["Obbligatoria."] });
        }

        var contact = await repository.GetByIdAsync(id, includeActivities: true, ct);
        if (contact is null)
        {
            return Results.NotFound();
        }

        contact.RecordCallOutcome(request.Outcome, request.Note);
        await unitOfWork.SaveChangesAsync(ct);

        return Results.Ok(ContactDetailDto.FromDomain(contact));
    }

    private static async Task<IResult> RecordReply(
        Guid id,
        RecordReplyRequest request,
        IContactRepository repository,
        IUnitOfWork unitOfWork,
        CancellationToken ct)
    {
        if (request.Channel != ActivityChannel.Email && request.Channel != ActivityChannel.LinkedIn)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["channel"] = ["Deve essere Email o LinkedIn."] });
        }
        if (string.IsNullOrWhiteSpace(request.Text))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["text"] = ["Obbligatorio."] });
        }

        var contact = await repository.GetByIdAsync(id, includeActivities: true, ct);
        if (contact is null)
        {
            return Results.NotFound();
        }

        if (request.Channel == ActivityChannel.Email)
        {
            contact.RecordReply(request.Text, request.Outcome);
        }
        else
        {
            contact.RegisterDmReply(request.Text, request.Outcome);
        }

        await unitOfWork.SaveChangesAsync(ct);
        return Results.Ok(ContactDetailDto.FromDomain(contact));
    }

    private static async Task<IResult> RecordCall(
        Guid id,
        RecordCallRequest request,
        IContactRepository repository,
        IUnitOfWork unitOfWork,
        CancellationToken ct)
    {
        var contact = await repository.GetByIdAsync(id, includeActivities: true, ct);
        if (contact is null)
        {
            return Results.NotFound();
        }

        if (request.Esito.HasValue)
        {
            contact.RecordCallEsito(request.Esito.Value, request.Note);
        }
        else
        {
            contact.ScheduleCall(request.ScheduledAt, request.Note);
        }

        await unitOfWork.SaveChangesAsync(ct);
        return Results.Ok(ContactDetailDto.FromDomain(contact));
    }
}
