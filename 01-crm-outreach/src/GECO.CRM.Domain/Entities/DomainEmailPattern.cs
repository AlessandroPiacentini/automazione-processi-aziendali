using GECO.CRM.Domain.Enums;

namespace GECO.CRM.Domain.Entities;

/// <summary>
/// Il pattern email dedotto per un dominio da email confermate (<c>EmailStatus</c>
/// Verificata/Consegnata), non da un'ipotesi. Una riga per <see cref="Domain"/>, aggiornata in place
/// dal ricalcolo periodico — non uno storico.
/// </summary>
public class DomainEmailPattern
{
    public Guid Id { get; private set; }
    public string Domain { get; private set; } = string.Empty;
    public EmailPatternType Pattern { get; private set; }
    public int ConfirmedSamples { get; private set; }
    public double Confidence { get; private set; }
    public DateTime LastUpdatedAt { get; private set; }

    private DomainEmailPattern()
    {
    }

    public static DomainEmailPattern Create(string domain, EmailPatternType pattern, int confirmedSamples, double confidence)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(domain);

        return new DomainEmailPattern
        {
            Id = Guid.NewGuid(),
            Domain = domain.ToLowerInvariant(),
            Pattern = pattern,
            ConfirmedSamples = confirmedSamples,
            Confidence = confidence,
            LastUpdatedAt = DateTime.UtcNow
        };
    }

    public void Update(EmailPatternType pattern, int confirmedSamples, double confidence)
    {
        Pattern = pattern;
        ConfirmedSamples = confirmedSamples;
        Confidence = confidence;
        LastUpdatedAt = DateTime.UtcNow;
    }
}
