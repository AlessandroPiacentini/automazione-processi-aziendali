namespace GECO.Omni.Workforce;

/// <summary>
/// Le regole che il Bus applica a ogni messaggio prima di accodarlo (doc 04 §2, doc 07 §1): gerarchia (ORG-1..3), tenant (ORG-8),
/// decision record (FR-062), scadenze (NFR-012), taint. Default deny.
/// </summary>
public interface IMessagePolicy
{
    /// <summary>Verifica il messaggio. Mai un'eccezione per un messaggio non valido: è un rifiuto con motivo.</summary>
    MessageVerdict Evaluate(BusMessage message);
}

/// <summary>Esito di <see cref="IMessagePolicy.Evaluate"/>.</summary>
/// <param name="Allowed">Vero se il messaggio può essere accodato.</param>
/// <param name="Reason">Il motivo del rifiuto.</param>
public sealed record MessageVerdict(bool Allowed, string? Reason = null)
{
    /// <summary>Ammesso.</summary>
    public static MessageVerdict Ok { get; } = new(true);

    /// <summary>Rifiutato.</summary>
    public static MessageVerdict Reject(string reason) => new(false, reason);
}
