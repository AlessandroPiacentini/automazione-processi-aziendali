using GECO.CRM.Domain.Enums;

namespace GECO.CRM.Domain.Entities;

/// <summary>Promemoria libero legato a un contatto (es. "richiamare a settembre") — non è un'Activity: non racconta cosa è successo, ma cosa va ancora fatto.</summary>
public class Reminder
{
    public Guid Id { get; private set; }
    public Guid ContactId { get; private set; }
    public DateTime DueDate { get; private set; }
    public string Text { get; private set; } = string.Empty;
    public ReminderStatus Status { get; private set; } = ReminderStatus.Aperto;
    public string CreatedBy { get; private set; } = string.Empty;
    public DateTime CreatedAt { get; private set; }

    private Reminder()
    {
    }

    public static Reminder Create(Guid contactId, DateTime dueDate, string text, string createdBy)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        ArgumentException.ThrowIfNullOrWhiteSpace(createdBy);

        return new Reminder
        {
            Id = Guid.NewGuid(),
            ContactId = contactId,
            DueDate = dueDate,
            Text = text,
            Status = ReminderStatus.Aperto,
            CreatedBy = createdBy,
            CreatedAt = DateTime.UtcNow
        };
    }

    /// <summary>Sposta/edita un promemoria (outreach_update_reminder) — solo i campi passati vengono modificati.</summary>
    public void Reschedule(DateTime? dueDate, string? text)
    {
        if (dueDate.HasValue)
        {
            DueDate = dueDate.Value;
        }
        if (text is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(text);
            Text = text;
        }
    }

    public void Close(ReminderStatus status)
    {
        if (status != ReminderStatus.Fatto && status != ReminderStatus.Annullato)
        {
            throw new ArgumentOutOfRangeException(nameof(status), status, "Un promemoria si chiude solo come Fatto o Annullato.");
        }
        Status = status;
    }
}
