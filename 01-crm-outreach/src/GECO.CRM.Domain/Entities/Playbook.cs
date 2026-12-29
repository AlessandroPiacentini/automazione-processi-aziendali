namespace GECO.CRM.Domain.Entities;

/// <summary>
/// Versione di playbook di un verticale — mai modificata in-place: ogni
/// salvataggio crea una versione nuova. Solo la versione con <see cref="IsSuperseded"/> false è attiva.
/// </summary>
public class Playbook
{
    public Guid Id { get; private set; }
    public Guid VerticalId { get; private set; }
    public int Version { get; private set; }
    public Guid? PreviousVersionId { get; private set; }
    public bool IsSuperseded { get; private set; }
    public string ContentJson { get; private set; } = string.Empty;
    public string ChangeReason { get; private set; } = string.Empty;
    /// <summary>Etichetta breve leggibile per questa versione (outreach_save_playbook la richiede). Non obbligatoria a livello di dominio: solo il tool MCP la impone.</summary>
    public string? VersionLabel { get; private set; }
    public string CreatedBy { get; private set; } = string.Empty;
    public DateTime CreatedAt { get; private set; }
    public Guid? DerivedFromAnalysisId { get; private set; }

    private Playbook()
    {
    }

    public static Playbook Create(Guid verticalId, string contentJson, string changeReason, string createdBy, string? versionLabel = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contentJson);
        ArgumentException.ThrowIfNullOrWhiteSpace(changeReason);
        ArgumentException.ThrowIfNullOrWhiteSpace(createdBy);

        return new Playbook
        {
            Id = Guid.NewGuid(),
            VerticalId = verticalId,
            Version = 1,
            PreviousVersionId = null,
            IsSuperseded = false,
            ContentJson = contentJson,
            ChangeReason = changeReason,
            VersionLabel = versionLabel,
            CreatedBy = createdBy,
            CreatedAt = DateTime.UtcNow,
            DerivedFromAnalysisId = null
        };
    }

    /// <summary>
    /// Crea la versione successiva e marca questa istanza come superseded. Non è una modifica
    /// in-place: la versione precedente resta leggibile, la nuova va persistita a parte
    /// (repository.AddAsync) insieme all'aggiornamento di questa (già tracciata da EF).
    /// </summary>
    public Playbook CreateNextVersion(string contentJson, string changeReason, string createdBy, Guid? derivedFromAnalysisId = null, string? versionLabel = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contentJson);
        ArgumentException.ThrowIfNullOrWhiteSpace(changeReason);
        ArgumentException.ThrowIfNullOrWhiteSpace(createdBy);
        if (IsSuperseded)
        {
            throw new InvalidOperationException("Solo la versione attiva (non superseded) del playbook può generare una nuova versione.");
        }

        var next = new Playbook
        {
            Id = Guid.NewGuid(),
            VerticalId = VerticalId,
            Version = Version + 1,
            PreviousVersionId = Id,
            IsSuperseded = false,
            ContentJson = contentJson,
            ChangeReason = changeReason,
            VersionLabel = versionLabel,
            CreatedBy = createdBy,
            CreatedAt = DateTime.UtcNow,
            DerivedFromAnalysisId = derivedFromAnalysisId
        };

        IsSuperseded = true;
        return next;
    }
}
