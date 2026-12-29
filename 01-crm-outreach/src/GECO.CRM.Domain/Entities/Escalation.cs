using GECO.CRM.Domain.Enums;

namespace GECO.CRM.Domain.Entities;

/// <summary>
/// Il canale di eccezione: "decidi tu, dimmi solo ciò che
/// non posso decidere io". La usano la blacklist di frasi, il rilevamento anomalie e i dossier.
/// Scadenze automatiche e interfaccia dedicata non sono implementate.
/// </summary>
public class Escalation
{
    public Guid Id { get; private set; }
    public EscalationType Type { get; private set; }
    public EscalationSeverity Severity { get; private set; }
    /// <summary>Il run che l'ha aperta — nullable perché non ogni escalation nasce da un AgentRun (es. una soglia metrica superata, osservata fuori da un run specifico).</summary>
    public Guid? RunId { get; private set; }
    public Guid? ContactId { get; private set; }
    public Guid? VerticalId { get; private set; }
    public Guid? DecisionId { get; private set; }
    public string Question { get; private set; } = string.Empty;
    public string Context { get; private set; } = string.Empty;
    /// <summary>Obbligatoria: un'escalation che dice "cosa faccio?" scarica il lavoro cognitivo su Alessandro.</summary>
    public string RecommendedAction { get; private set; } = string.Empty;
    public string? Options { get; private set; }
    public DateTime? ExpiresAt { get; private set; }
    public string? DefaultOnExpiry { get; private set; }
    public EscalationStatus Status { get; private set; } = EscalationStatus.Aperta;
    public string? Resolution { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime? ResolvedAt { get; private set; }

    private Escalation()
    {
    }

    public static Escalation Create(
        EscalationType type, EscalationSeverity severity, string question, string context, string recommendedAction,
        Guid? runId = null, Guid? contactId = null, Guid? verticalId = null, Guid? decisionId = null,
        string? options = null, DateTime? expiresAt = null, string? defaultOnExpiry = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(question);
        ArgumentException.ThrowIfNullOrWhiteSpace(context);
        ArgumentException.ThrowIfNullOrWhiteSpace(recommendedAction);

        return new Escalation
        {
            Id = Guid.NewGuid(),
            Type = type,
            Severity = severity,
            RunId = runId,
            ContactId = contactId,
            VerticalId = verticalId,
            DecisionId = decisionId,
            Question = question,
            Context = context,
            RecommendedAction = recommendedAction,
            Options = options,
            ExpiresAt = expiresAt,
            DefaultOnExpiry = defaultOnExpiry,
            Status = EscalationStatus.Aperta,
            CreatedAt = DateTime.UtcNow
        };
    }

    /// <summary>Minimale di proposito: la scadenza automatica (Scaduta/DefaultOnExpiry applicato) non è implementata.</summary>
    public void Resolve(string resolution)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(resolution);
        if (Status != EscalationStatus.Aperta)
        {
            throw new InvalidOperationException($"L'escalation è già in stato {Status}: non può essere risolta.");
        }

        Status = EscalationStatus.Risolta;
        Resolution = resolution;
        ResolvedAt = DateTime.UtcNow;
    }
}
