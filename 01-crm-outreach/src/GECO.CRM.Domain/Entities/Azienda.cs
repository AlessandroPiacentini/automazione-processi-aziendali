using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Normalization;

namespace GECO.CRM.Domain.Entities;

/// <summary>
/// Una società, dentro un verticale. Prima di questa
/// entità, <see cref="Contact.Company"/> era una stringa libera: non si poteva sapere quanti contatti
/// vivessero nella stessa azienda, né tenerne un dossier, né ricordarsi di averla già scartata.
/// </summary>
public class Azienda
{
    public Guid Id { get; private set; }
    public Guid VerticalId { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public string NameNormalized { get; private set; } = string.Empty;
    public string? PartitaIva { get; private set; }
    public string? Website { get; private set; }
    /// <summary>Chiave del cap per dominio (G2) — valorizzato solo da email confermate, mai indovinato.</summary>
    public string? EmailDomain { get; private set; }
    public string? City { get; private set; }
    public string? Province { get; private set; }
    public int? Employees { get; private set; }
    public decimal? Revenue { get; private set; }
    public int FitScore { get; private set; }
    public string? FitReason { get; private set; }
    public AziendaStatus Status { get; private set; } = AziendaStatus.Candidata;
    /// <summary>Perché è stata scartata — senza questo il Sourcer la ripescherebbe ogni mese.</summary>
    public string? DiscardReason { get; private set; }
    public string SourceName { get; private set; } = string.Empty;
    public string? SourceUrl { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime UpdatedAt { get; private set; }

    private Azienda()
    {
    }

    public static Azienda Create(
        Guid verticalId, string name, string sourceName, string? sourceUrl = null,
        string? city = null, string? province = null, string? website = null,
        string? partitaIva = null, int? employees = null, decimal? revenue = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceName);

        var now = DateTime.UtcNow;
        return new Azienda
        {
            Id = Guid.NewGuid(),
            VerticalId = verticalId,
            Name = name.Trim(),
            NameNormalized = CompanyNameNormalizer.Normalize(name),
            PartitaIva = partitaIva,
            Website = website,
            City = city,
            Province = province,
            Employees = employees,
            Revenue = revenue,
            Status = AziendaStatus.Candidata,
            SourceName = sourceName,
            SourceUrl = sourceUrl,
            CreatedAt = now,
            UpdatedAt = now
        };
    }

    /// <summary>Rinomina, tenendo NameNormalized in sincrono (richiesto da outreach_upsert_azienda).</summary>
    public void Rename(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name.Trim();
        NameNormalized = CompanyNameNormalizer.Normalize(name);
        Touch();
    }

    /// <summary>Aggiorna i campi descrittivi: solo i valori passati vengono modificati, stesso pattern di ContactMcpTools.UpdateFields.</summary>
    public void UpdateDetails(string? website = null, string? city = null, string? province = null, string? partitaIva = null, int? employees = null, decimal? revenue = null, string? sourceUrl = null)
    {
        if (website is not null) Website = website;
        if (city is not null) City = city;
        if (province is not null) Province = province;
        if (partitaIva is not null) PartitaIva = partitaIva;
        if (employees.HasValue) Employees = employees;
        if (revenue.HasValue) Revenue = revenue;
        if (sourceUrl is not null) SourceUrl = sourceUrl;
        Touch();
    }

    public void Qualify(int score, string reason)
    {
        if (score is < 0 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(score), score, "Il FitScore deve essere tra 0 e 100.");
        }
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        FitScore = score;
        FitReason = reason;
        Status = AziendaStatus.Qualificata;
        DiscardReason = null;
        Touch();
    }

    public void Discard(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        Status = AziendaStatus.Scartata;
        DiscardReason = reason;
        Touch();
    }

    public void SetEmailDomain(string? emailDomain)
    {
        EmailDomain = emailDomain;
        Touch();
    }

    public void MarkAsClient()
    {
        Status = AziendaStatus.Cliente;
        DiscardReason = null;
        Touch();
    }

    private void Touch() => UpdatedAt = DateTime.UtcNow;
}
