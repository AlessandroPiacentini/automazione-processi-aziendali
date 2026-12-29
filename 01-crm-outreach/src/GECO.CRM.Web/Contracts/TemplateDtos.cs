using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;

namespace GECO.CRM.Web.Contracts;

public sealed record EmailTemplateDto(Guid Id, string Key, string Subject, string HtmlBody, string Segment, TemplateVariant Variant, DateTime CreatedAt, DateTime UpdatedAt)
{
    public static EmailTemplateDto FromDomain(EmailTemplate t) => new(t.Id, t.Key, t.Subject, t.HtmlBody, t.Segment, t.Variant, t.CreatedAt, t.UpdatedAt);
}

public sealed record CreateTemplateRequest(string Key, string Subject, string HtmlBody, string? Segment, TemplateVariant Variant);
