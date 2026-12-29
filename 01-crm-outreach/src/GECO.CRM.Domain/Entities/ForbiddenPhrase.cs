namespace GECO.CRM.Domain.Entities;

/// <summary>
/// La blacklist di frasi (G11) — dati, non codice: chi
/// l'ha aggiunta e perché è tracciato quanto chi l'ha tolta. <see cref="Deactivate"/> non è chiamato
/// da nessun tool MCP: solo la UI autenticata la invoca, valorizzando
/// <see cref="DeactivatedBy"/> con l'identità OIDC reale — legare il permesso a <see cref="AddedBy"/>
/// sarebbe un errore (chi ha inserito ≠ chi può togliere).
/// </summary>
public class ForbiddenPhrase
{
    public Guid Id { get; private set; }
    /// <summary>Null = vietata globalmente, su tutti i verticali.</summary>
    public Guid? VerticalId { get; private set; }
    public string Phrase { get; private set; } = string.Empty;
    public string Reason { get; private set; } = string.Empty;
    public string AddedBy { get; private set; } = string.Empty;
    public DateTime AddedAt { get; private set; }
    public bool IsActive { get; private set; } = true;
    public string? DeactivatedBy { get; private set; }
    public DateTime? DeactivatedAt { get; private set; }
    public string? DeactivationReason { get; private set; }

    private ForbiddenPhrase()
    {
    }

    public static ForbiddenPhrase Create(string phrase, string reason, string addedBy, Guid? verticalId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(phrase);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        ArgumentException.ThrowIfNullOrWhiteSpace(addedBy);

        return new ForbiddenPhrase
        {
            Id = Guid.NewGuid(),
            Phrase = phrase,
            Reason = reason,
            AddedBy = addedBy,
            AddedAt = DateTime.UtcNow,
            VerticalId = verticalId,
            IsActive = true
        };
    }

    public void Deactivate(string deactivatedBy, string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deactivatedBy);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        if (!IsActive)
        {
            throw new InvalidOperationException("La frase è già disattivata.");
        }

        IsActive = false;
        DeactivatedBy = deactivatedBy;
        DeactivatedAt = DateTime.UtcNow;
        DeactivationReason = reason;
    }
}
