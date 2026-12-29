using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Web.Contracts;

namespace GECO.CRM.Web.Endpoints;

public static class ReminderEndpoints
{
    public static IEndpointRouteBuilder MapReminderEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/reminders").WithTags("Reminders");

        group.MapGet("/", ListReminders).WithName("ListReminders");
        group.MapPost("/", CreateReminder).WithName("CreateReminder");
        group.MapPatch("/{id:guid}", CloseReminder).WithName("CloseReminder");

        return app;
    }

    private static async Task<IResult> ListReminders(
        IReminderRepository repository,
        CancellationToken ct,
        bool open = true,
        DateTime? dueBefore = null)
    {
        if (!open)
        {
            return Results.Problem(detail: "open=false non è supportato: non esiste ancora una lista storica di tutti i promemoria.", statusCode: StatusCodes.Status400BadRequest);
        }

        var reminders = await repository.GetOpenAsync(dueBefore, ct);
        return Results.Ok(reminders.Select(ReminderDto.FromDomain).ToList());
    }

    private static async Task<IResult> CreateReminder(
        CreateReminderRequest request,
        IContactRepository contactRepository,
        IReminderRepository reminderRepository,
        IUnitOfWork unitOfWork,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Text))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["text"] = ["Obbligatorio."] });
        }

        var contact = await contactRepository.GetByIdAsync(request.ContactId, includeActivities: false, ct);
        if (contact is null)
        {
            return Results.Problem(detail: $"Contact {request.ContactId} non trovato.", statusCode: StatusCodes.Status404NotFound);
        }

        var reminder = Reminder.Create(request.ContactId, request.DueDate, request.Text, request.CreatedBy ?? "Alessandro");
        await reminderRepository.AddAsync(reminder, ct);
        await unitOfWork.SaveChangesAsync(ct);

        return Results.Created($"/api/reminders/{reminder.Id}", ReminderDto.FromDomain(reminder));
    }

    private static async Task<IResult> CloseReminder(
        Guid id,
        CloseReminderRequest request,
        IReminderRepository repository,
        IUnitOfWork unitOfWork,
        CancellationToken ct)
    {
        var reminder = await repository.GetByIdAsync(id, ct);
        if (reminder is null)
        {
            return Results.NotFound();
        }

        try
        {
            reminder.Close(request.Status);
        }
        catch (ArgumentOutOfRangeException ex)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["status"] = [ex.Message] });
        }

        await unitOfWork.SaveChangesAsync(ct);
        return Results.Ok(ReminderDto.FromDomain(reminder));
    }
}
