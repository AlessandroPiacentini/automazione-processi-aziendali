using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;

namespace GECO.CRM.Web.Contracts;

public sealed record ContactListItemDto(
    Guid Id,
    string? Company,
    string FullName,
    string? Role,
    string? Email,
    EmailStatus EmailStatus,
    Stage Stage,
    string Segment,
    string? Phone,
    LinkedInStatus LinkedInStatus,
    string Owner,
    DateTime UpdatedAt)
{
    public static ContactListItemDto FromDomain(Contact c) => new(
        c.Id, c.Company, c.FullName, c.Role, c.Email, c.EmailStatus, c.Stage, c.Segment, c.Phone, c.LinkedInStatus, c.Owner, c.UpdatedAt);
}

public sealed record ContactDetailDto(
    Guid Id,
    string? Company,
    string FullName,
    string? Role,
    string? Email,
    EmailStatus EmailStatus,
    EmailSource? EmailSource,
    string? Phone,
    ContactSource Source,
    string Segment,
    Stage Stage,
    string? LinkedInUrl,
    LinkedInStatus LinkedInStatus,
    bool DmSent,
    DateTime? DmSentAt,
    string? DmText,
    string Owner,
    string? TemplateKey,
    string? TemplateVariant,
    bool Consent,
    bool Unsubscribed,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    IReadOnlyList<ActivityDto> Activities)
{
    public static ContactDetailDto FromDomain(Contact c) => new(
        c.Id, c.Company, c.FullName, c.Role, c.Email, c.EmailStatus, c.EmailSource, c.Phone, c.Source,
        c.Segment, c.Stage, c.LinkedInUrl, c.LinkedInStatus, c.DmSent, c.DmSentAt, c.DmText, c.Owner,
        c.TemplateKey, c.TemplateVariant, c.Consent, c.Unsubscribed, c.CreatedAt, c.UpdatedAt,
        c.Activities.OrderByDescending(a => a.Timestamp).Select(ActivityDto.FromDomain).ToList());
}

public sealed record CreateContactRequest(
    string FullName,
    string? Company,
    string? Role,
    string? Segment,
    ContactSource? Source,
    string? Owner,
    string? Phone,
    string? Email,
    EmailSource? EmailSource);

/// <summary>PATCH: solo i campi presenti (non null) vengono applicati — non è possibile azzerare un campo a null tramite questo endpoint.</summary>
public sealed record UpdateContactRequest(
    string? Company,
    string? FullName,
    string? Role,
    string? Phone,
    string? Segment,
    string? LinkedInUrl,
    string? Owner,
    string? TemplateKey,
    string? TemplateVariant,
    bool? Consent,
    Stage? Stage,
    string? Email,
    EmailSource? EmailSource,
    EmailStatus? EmailStatus);
