using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;

namespace GECO.CRM.Web.Contracts;

public sealed record VerticalDto(Guid Id, string Key, string Name, VerticalStatus Status, DateTime CreatedAt, DateTime UpdatedAt, DateTime? ActivatedAt, string? PauseReason)
{
    public static VerticalDto FromDomain(Vertical v) => new(v.Id, v.Key, v.Name, v.Status, v.CreatedAt, v.UpdatedAt, v.ActivatedAt, v.PauseReason);
}

public sealed record CreateVerticalRequest(string Key, string Name);

public sealed record PlaybookDto(
    Guid Id, Guid VerticalId, int Version, Guid? PreviousVersionId, bool IsSuperseded,
    string ContentJson, string ChangeReason, string? VersionLabel, string CreatedBy, DateTime CreatedAt, Guid? DerivedFromAnalysisId)
{
    public static PlaybookDto FromDomain(Playbook p) => new(
        p.Id, p.VerticalId, p.Version, p.PreviousVersionId, p.IsSuperseded,
        p.ContentJson, p.ChangeReason, p.VersionLabel, p.CreatedBy, p.CreatedAt, p.DerivedFromAnalysisId);
}

/// <summary>
/// CreatedBy qui è un campo del form, non un'identità verificata: l'endpoint gira dietro OIDC (solo
/// Alessandro può autenticarsi), ma non esiste ancora un collegamento fra sessione autenticata e questo
/// campo. Per ora, se omesso, vale "Alessandro".
/// </summary>
public sealed record SavePlaybookRequest(string ContentJson, string ChangeReason, string? VersionLabel, string? CreatedBy, Guid? DerivedFromAnalysisId);
