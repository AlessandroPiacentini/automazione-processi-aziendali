using System.ComponentModel;
using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace GECO.CRM.Web.Mcp;

[McpServerToolType]
public static class ReminderMcpTools
{
    [McpServerTool(Name = "outreach_create_reminder"), Description("Crea un promemoria legato a un contatto (es. \"richiamare a settembre\").")]
    public static async Task<McpReminderDto> CreateReminder(
        IContactRepository contactRepository,
        IReminderRepository reminderRepository,
        IUnitOfWork unitOfWork,
        string contactId,
        [Description("ISO 8601 — data di scadenza.")] DateTime dueDate,
        string text,
        [Description("Chi lo crea — default 'Claude'.")] string createdBy = "Claude",
        CancellationToken cancellationToken = default)
    {
        var id = ParseGuidOrThrow(contactId);
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new McpException("text è obbligatorio.");
        }

        var contact = await contactRepository.GetByIdAsync(id, includeActivities: false, cancellationToken)
            ?? throw new McpException($"Contatto {contactId} non trovato.");

        var reminder = Reminder.Create(contact.Id, dueDate, text, createdBy);
        await reminderRepository.AddAsync(reminder, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return ToDto(reminder);
    }

    [McpServerTool(Name = "outreach_list_reminders"), Description("Elenca i promemoria aperti (default), opzionalmente solo quelli in scadenza entro una data.")]
    public static async Task<IReadOnlyList<McpReminderDto>> ListReminders(
        IReminderRepository repository,
        bool open = true,
        [Description("ISO 8601, opzionale — solo promemoria con scadenza entro questa data.")] DateTime? dueBefore = null,
        CancellationToken cancellationToken = default)
    {
        if (!open)
        {
            throw new McpException("open=false non è supportato: non esiste ancora una lista storica di tutti i promemoria.");
        }

        var reminders = await repository.GetOpenAsync(dueBefore, cancellationToken);
        return reminders.Select(ToDto).ToList();
    }

    [McpServerTool(Name = "outreach_close_reminder"), Description("Chiude un promemoria come Fatto (default) o Annullato.")]
    public static async Task<McpReminderDto> CloseReminder(
        IReminderRepository repository,
        IUnitOfWork unitOfWork,
        string reminderId,
        [Description("Fatto o Annullato.")] string status = "Fatto",
        CancellationToken cancellationToken = default)
    {
        var id = ParseGuidOrThrow(reminderId);
        if (!Enum.TryParse<ReminderStatus>(status, true, out var statusValue))
        {
            throw new McpException($"status '{status}' non valido.");
        }

        var reminder = await repository.GetByIdAsync(id, cancellationToken)
            ?? throw new McpException($"Promemoria {reminderId} non trovato.");

        try
        {
            reminder.Close(statusValue);
        }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new McpException(ex.Message, ex);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ToDto(reminder);
    }

    [McpServerTool(Name = "outreach_update_reminder"), Description("Sposta/edita un promemoria esistente — solo i campi passati vengono modificati.")]
    public static async Task<McpReminderDto> UpdateReminder(
        IReminderRepository repository,
        IUnitOfWork unitOfWork,
        string reminderId,
        [Description("ISO 8601, opzionale — nuova scadenza.")] DateTime? dueDate = null,
        string? text = null,
        CancellationToken cancellationToken = default)
    {
        var id = ParseGuidOrThrow(reminderId);
        var reminder = await repository.GetByIdAsync(id, cancellationToken)
            ?? throw new McpException($"Promemoria {reminderId} non trovato.");

        try
        {
            reminder.Reschedule(dueDate, text);
        }
        catch (ArgumentException ex)
        {
            throw new McpException(ex.Message, ex);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ToDto(reminder);
    }

    private static Guid ParseGuidOrThrow(string id) =>
        Guid.TryParse(id, out var guid) ? guid : throw new McpException($"'{id}' non è un Guid valido.");

    private static McpReminderDto ToDto(Reminder r) =>
        new(r.Id, r.ContactId, r.DueDate, r.Text, r.Status.ToString(), r.CreatedBy, r.CreatedAt);
}
