using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Validation;

namespace GECO.CRM.Domain.Entities;

/// <summary>
/// Un mercato verticale (CQS, dogane, ...): la partizione primaria di dati per l'outreach autonomo
/// multi-verticale. <see cref="Key"/> è il valore
/// semantico riusato ovunque (Contact.Segment come sotto-segmento, prefisso dei template, tenantId
/// della memoria).
/// </summary>
public class Vertical
{
    public Guid Id { get; private set; }
    public string Key { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public VerticalStatus Status { get; private set; } = VerticalStatus.Bozza;
    public DateTime CreatedAt { get; private set; }
    /// <summary>Ultima modifica (colonna "data ultima modifica" di /verticali).</summary>
    public DateTime UpdatedAt { get; private set; }
    public DateTime? ActivatedAt { get; private set; }
    public string? PauseReason { get; private set; }

    private Vertical()
    {
    }

    public static Vertical Create(string key, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var now = DateTime.UtcNow;
        return new Vertical
        {
            Id = Guid.NewGuid(),
            Key = key.Trim().ToLowerInvariant(),
            Name = name.Trim(),
            Status = VerticalStatus.Bozza,
            CreatedAt = now,
            UpdatedAt = now
        };
    }

    /// <summary>
    /// Passa ad Attivo solo se <paramref name="activePlaybook"/> soddisfa i prerequisiti dello
    /// Stadio 0: ≥2 fonti, ≥2 angoli con prova, cap dichiarati, vincoli normativi presenti.
    /// Lancia con l'elenco puntuale di ciò che manca — mai un booleano muto.
    /// </summary>
    public void Activate(Playbook activePlaybook)
    {
        ArgumentNullException.ThrowIfNull(activePlaybook);
        if (activePlaybook.VerticalId != Id)
        {
            throw new ArgumentException("Il playbook passato non appartiene a questo verticale.", nameof(activePlaybook));
        }
        if (activePlaybook.IsSuperseded)
        {
            throw new ArgumentException("Solo il playbook attivo (non superseded) può abilitare l'attivazione del verticale.", nameof(activePlaybook));
        }

        var missing = PlaybookValidator.ValidateForActivation(activePlaybook.ContentJson);
        if (missing.Count > 0)
        {
            throw new InvalidOperationException(
                $"Il verticale '{Key}' non può essere attivato: {string.Join("; ", missing)}.");
        }

        Status = VerticalStatus.Attivo;
        ActivatedAt = DateTime.UtcNow;
        PauseReason = null;
        Touch();
    }

    /// <summary>Rinomina (richiesto da outreach_upsert_vertical: Key resta la chiave semantica stabile, solo Name è editabile).</summary>
    public void Rename(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name.Trim();
        Touch();
    }

    public void Pause(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        Status = VerticalStatus.InPausa;
        PauseReason = reason;
        Touch();
    }

    public void Archive(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        Status = VerticalStatus.Archiviato;
        PauseReason = reason;
        Touch();
    }

    private void Touch() => UpdatedAt = DateTime.UtcNow;
}
