using System.Text.Json;
using GECO.CRM.Domain.Enums;

namespace GECO.CRM.Domain.Entities;

/// <summary>
/// Ricerca su un'azienda. Se
/// <see cref="InvalidatesThesis"/> è true il sistema deve fermarsi da solo, non scrivere comunque il
/// messaggio (l'apertura dell'Escalation e lo scarto dell'Azienda sono orchestrati dal servizio
/// applicativo, non qui — toccano altri aggregati). Versionato **come il playbook** (vecchie versioni
/// conservate): <see cref="PreviousVersionId"/>/<see cref="IsSuperseded"/> aggiunti per
/// coerenza con <see cref="Playbook"/>, mai una modifica in-place.
/// </summary>
public class Dossier
{
    private const int DefaultExpiryDays = 180;

    public Guid Id { get; private set; }
    public Guid AziendaId { get; private set; }
    /// <summary>Null = dossier d'azienda (non su una persona specifica).</summary>
    public Guid? ContactId { get; private set; }
    public int Version { get; private set; }
    public Guid? PreviousVersionId { get; private set; }
    public bool IsSuperseded { get; private set; }
    public DossierDepth Depth { get; private set; }
    public string ContentJson { get; private set; } = string.Empty;
    public string SourcesJson { get; private set; } = string.Empty;
    public double Confidence { get; private set; }
    public bool InvalidatesThesis { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime? ExpiresAt { get; private set; }

    private Dossier()
    {
    }

    public static Dossier Create(
        Guid aziendaId, Guid? contactId, DossierDepth depth, string contentJson, string sourcesJson, double confidence, bool invalidatesThesis)
    {
        ValidateSources(sourcesJson);
        ValidateControprove(contentJson);
        ValidateConfidence(confidence);

        var now = DateTime.UtcNow;
        return new Dossier
        {
            Id = Guid.NewGuid(),
            AziendaId = aziendaId,
            ContactId = contactId,
            Version = 1,
            PreviousVersionId = null,
            IsSuperseded = false,
            Depth = depth,
            ContentJson = contentJson,
            SourcesJson = sourcesJson,
            Confidence = confidence,
            InvalidatesThesis = invalidatesThesis,
            CreatedAt = now,
            ExpiresAt = now.AddDays(DefaultExpiryDays)
        };
    }

    /// <summary>Non una modifica in-place: la versione precedente resta leggibile, la nuova va persistita a parte (repository.AddAsync) insieme all'aggiornamento di questa (già tracciata da EF) — stesso pattern di Playbook.CreateNextVersion.</summary>
    public Dossier CreateNextVersion(DossierDepth depth, string contentJson, string sourcesJson, double confidence, bool invalidatesThesis)
    {
        ValidateSources(sourcesJson);
        ValidateControprove(contentJson);
        ValidateConfidence(confidence);
        if (IsSuperseded)
        {
            throw new InvalidOperationException("Solo la versione attiva (non superseded) del dossier può generare una nuova versione.");
        }

        var now = DateTime.UtcNow;
        var next = new Dossier
        {
            Id = Guid.NewGuid(),
            AziendaId = AziendaId,
            ContactId = ContactId,
            Version = Version + 1,
            PreviousVersionId = Id,
            IsSuperseded = false,
            Depth = depth,
            ContentJson = contentJson,
            SourcesJson = sourcesJson,
            Confidence = confidence,
            InvalidatesThesis = invalidatesThesis,
            CreatedAt = now,
            ExpiresAt = now.AddDays(DefaultExpiryDays)
        };

        IsSuperseded = true;
        return next;
    }

    /// <summary>"Un dossier senza fonti non è un dossier" — vuoto/assente o un array JSON vuoto sono entrambi rifiutati.</summary>
    private static void ValidateSources(string sourcesJson)
    {
        if (string.IsNullOrWhiteSpace(sourcesJson))
        {
            throw new ArgumentException("Un dossier senza fonti non è un dossier.", nameof(sourcesJson));
        }

        JsonElement root;
        try
        {
            root = JsonDocument.Parse(sourcesJson).RootElement;
        }
        catch (JsonException ex)
        {
            throw new ArgumentException($"sourcesJson non è JSON valido: {ex.Message}", nameof(sourcesJson));
        }

        if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() == 0)
        {
            throw new ArgumentException("Un dossier senza fonti non è un dossier.", nameof(sourcesJson));
        }
    }

    /// <summary>"controprove" deve essere presente in ContentJson, anche come lista vuota esplicita — assente ≠ vuota: assente significa che non ho cercato.</summary>
    private static void ValidateControprove(string contentJson)
    {
        if (string.IsNullOrWhiteSpace(contentJson))
        {
            throw new ArgumentException("contentJson deve dichiarare esplicitamente 'controprove' (anche come lista vuota).", nameof(contentJson));
        }

        JsonElement root;
        try
        {
            root = JsonDocument.Parse(contentJson).RootElement;
        }
        catch (JsonException ex)
        {
            throw new ArgumentException($"contentJson non è JSON valido: {ex.Message}", nameof(contentJson));
        }

        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("controprove", out _))
        {
            throw new ArgumentException("contentJson deve dichiarare esplicitamente 'controprove' (anche come lista vuota) — assente significa che non è stata cercata, non che non ce ne sono.", nameof(contentJson));
        }
    }

    private static void ValidateConfidence(double confidence)
    {
        if (confidence is < 0 or > 1)
        {
            throw new ArgumentOutOfRangeException(nameof(confidence), confidence, "Confidence deve essere tra 0 e 1.");
        }
    }
}
