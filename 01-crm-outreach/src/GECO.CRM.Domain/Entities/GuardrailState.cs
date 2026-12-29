namespace GECO.CRM.Domain.Entities;

/// <summary>
/// Il kill switch — una riga per scope
/// (<c>"global"</c> o <c>"vertical:{key}"</c>). Una riga assente equivale a "abilitato": non si
/// pre-semina una riga per ogni verticale, la si crea solo la prima volta che qualcuno lo disabilita.
/// </summary>
public class GuardrailState
{
    public Guid Id { get; private set; }
    public string Scope { get; private set; } = string.Empty;
    public bool SendingEnabled { get; private set; } = true;
    public string? DisabledReason { get; private set; }
    public string? DisabledBy { get; private set; }
    public DateTime? DisabledAt { get; private set; }
    public DateTime UpdatedAt { get; private set; }

    private GuardrailState()
    {
    }

    public static GuardrailState CreateEnabled(string scope)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scope);
        return new GuardrailState
        {
            Id = Guid.NewGuid(),
            Scope = scope,
            SendingEnabled = true,
            UpdatedAt = DateTime.UtcNow
        };
    }

    public void Disable(string reason, string by)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        ArgumentException.ThrowIfNullOrWhiteSpace(by);

        SendingEnabled = false;
        DisabledReason = reason;
        DisabledBy = by;
        DisabledAt = DateTime.UtcNow;
        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>Chi riabilita non è tracciato in un campo proprio: l'unica traccia storica è che DisabledBy/DisabledReason/DisabledAt tornano null.</summary>
    public void Enable()
    {
        SendingEnabled = true;
        DisabledReason = null;
        DisabledBy = null;
        DisabledAt = null;
        UpdatedAt = DateTime.UtcNow;
    }
}
