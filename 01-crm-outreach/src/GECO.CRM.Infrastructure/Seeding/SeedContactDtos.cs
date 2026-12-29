namespace GECO.CRM.Infrastructure.Seeding;

/// <summary>Shape di <c>seed-contacts.json</c> — contatti già normalizzati sul modello di dominio (fonte primaria del seed).</summary>
public sealed class SeedContactsFile
{
    public int SchemaVersion { get; set; }
    public int Count { get; set; }
    public List<SeedContactDto> Contacts { get; set; } = [];
}

public sealed class SeedContactDto
{
    public string? Company { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string? Role { get; set; }
    public string? Email { get; set; }
    public string? EmailStatus { get; set; }
    public string? EmailSource { get; set; }
    public string? Phone { get; set; }
    public string? Source { get; set; }
    public string? LinkedInStatus { get; set; }
    public bool DmSent { get; set; }
    public DateTime? DmSentDate { get; set; }
    public string? Stage { get; set; }
    public string? TemplateVariant { get; set; }
    public string? Notes { get; set; }
    public List<SeedActivityDto> Activities { get; set; } = [];
}

public sealed class SeedActivityDto
{
    public string? Type { get; set; }
    public string? Channel { get; set; }
    public string? Actor { get; set; }
    public DateTime? Date { get; set; }
    public string? Text { get; set; }
}
