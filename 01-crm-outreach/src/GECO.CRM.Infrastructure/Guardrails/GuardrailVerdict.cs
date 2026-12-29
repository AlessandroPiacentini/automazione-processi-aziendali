namespace GECO.CRM.Infrastructure.Guardrails;

/// <summary>
/// Esito di <see cref="GuardrailEvaluator.EvaluateAsync"/>.
/// <see cref="Terminal"/> distingue un blocco temporaneo (resta InCoda, si ritenta)
/// da uno definitivo (va Fallita, es. EmailStatus irrecuperabile G7) — l'unico caso Terminal oggi.
/// </summary>
public sealed record GuardrailVerdict(bool Allowed, string? BlockedBy, string? Detail, DateTime? RetryAfter, bool Terminal = false)
{
    public static GuardrailVerdict Allow() => new(true, null, null, null);

    public static GuardrailVerdict Block(string blockedBy, string detail, DateTime? retryAfter = null) =>
        new(false, blockedBy, detail, retryAfter);

    /// <summary>Blocco definitivo (G7): il job va Fallita, non resta InCoda — la condizione non cambierà da sola al prossimo giro.</summary>
    public static GuardrailVerdict Reject(string blockedBy, string detail) =>
        new(false, blockedBy, detail, null, Terminal: true);
}
