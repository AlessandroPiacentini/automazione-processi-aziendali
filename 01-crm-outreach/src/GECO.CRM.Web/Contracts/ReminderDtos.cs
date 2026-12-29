using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;

namespace GECO.CRM.Web.Contracts;

public sealed record ReminderDto(Guid Id, Guid ContactId, DateTime DueDate, string Text, ReminderStatus Status, string CreatedBy, DateTime CreatedAt)
{
    public static ReminderDto FromDomain(Reminder r) => new(r.Id, r.ContactId, r.DueDate, r.Text, r.Status, r.CreatedBy, r.CreatedAt);
}

public sealed record CreateReminderRequest(Guid ContactId, DateTime DueDate, string Text, string? CreatedBy);

public sealed record CloseReminderRequest(ReminderStatus Status);
