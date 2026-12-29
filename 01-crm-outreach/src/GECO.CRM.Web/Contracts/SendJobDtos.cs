using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;

namespace GECO.CRM.Web.Contracts;

public sealed record SendJobDto(Guid Id, Guid ContactId, string TemplateKey, SendStatus Status, DateTime ScheduledAt, DateTime? SentAt, string? Error)
{
    public static SendJobDto FromDomain(SendJob j) => new(j.Id, j.ContactId, j.TemplateKey, j.Status, j.ScheduledAt, j.SentAt, j.Error);
}

public sealed record CreateSendJobRequest(Guid ContactId, string TemplateKey, DateTime? ScheduledAt);
