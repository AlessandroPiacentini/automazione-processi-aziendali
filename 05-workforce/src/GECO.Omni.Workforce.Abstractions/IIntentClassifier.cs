namespace GECO.Omni.Workforce;

/// <summary>
/// Il classificatore del Router (livello 4, doc 07 §4): dato un messaggio del CEO che né un prefisso né una regola hanno instradato,
/// sceglie fra i destinatari possibili. È un LLM economico, quindi il suo output è <b>non fidato</b>: il Router accetta solo un
/// destinatario fra quelli elencati e solo sopra la soglia di confidenza.
/// </summary>
public interface IIntentClassifier
{
    /// <summary>Classifica il testo. Null se non riesce (errore, risposta illeggibile): il Router chiede al CEO.</summary>
    ValueTask<IntentClassification?> ClassifyAsync(string text, IReadOnlyList<RoutingTarget> targets, CancellationToken ct = default);
}

/// <summary>Un destinatario possibile di un messaggio del CEO.</summary>
/// <param name="AgentId">Id dell'agente.</param>
/// <param name="Name">Nome leggibile.</param>
/// <param name="Mission">Mansione in una riga.</param>
public sealed record RoutingTarget(string AgentId, string Name, string Mission);

/// <summary>Esito del classificatore.</summary>
/// <param name="To">Id dell'agente scelto.</param>
/// <param name="Confidence">Confidenza da 0 a 1.</param>
/// <param name="Rewritten">Il compito riformulato, se lo ha riformulato (non fidato: il Router usa il testo originale del CEO).</param>
public sealed record IntentClassification(string To, double Confidence, string? Rewritten = null);
