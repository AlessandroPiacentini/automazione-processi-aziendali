namespace GECO.Omni.Workforce;

/// <summary>
/// Chi c'è dietro una sessione: il Runner registra la sessione <b>prima</b> di avviarla, e chi riceve una richiesta
/// da dentro la sessione (hook, API del bus) risolve l'identità da qui invece di fidarsi di ciò che la richiesta dichiara.
/// Una sessione sconosciuta non ha identità: chi la incontra nega.
/// </summary>
public interface IAgentSessionRegistry
{
    /// <summary>Associa la sessione all'agente per la durata del turno.</summary>
    void Register(AgentSession session);

    /// <summary>Toglie l'associazione (a fine turno): da qui in poi né la sessione né il suo token risolvono.</summary>
    void Unregister(Guid sessionId);

    /// <summary>La sessione, o null se non è registrata.</summary>
    AgentSession? Resolve(Guid sessionId);

    /// <summary>
    /// Segna la sessione come contaminata da contenuto esterno (l'agente ha letto testo di terzi): da qui in poi il suo trust è
    /// <see cref="TrustLevel.ExternalSanitized"/> fino a fine turno. Non si torna indietro.
    /// </summary>
    void MarkExternal(Guid sessionId);

    /// <summary>La sessione a cui appartiene il token di turno (ADR-010), o null.</summary>
    AgentSession? ResolveByToken(string? busToken);
}

/// <summary>
/// Un turno di un agente come lo vede il sistema. Tutti i campi li imposta il Runner, nessuno l'agente.
/// </summary>
/// <param name="SessionId">Sessione del runtime (scelta dal Runner).</param>
/// <param name="Identity">Agente e tenant.</param>
/// <param name="TraceId">Trace della richiesta che ha avviato il turno (FR-061).</param>
/// <param name="SpanId">Span del turno.</param>
/// <param name="CorrelationId">Thread del task: le risposte del CEO tornano qui.</param>
/// <param name="Trust">Taint del turno: se il task deriva da input esterni, tutto ciò che l'agente produce lo eredita (doc 07 §1).</param>
/// <param name="BusToken">Token casuale del turno con cui <c>geco-bus</c> si presenta all'API del bus (ADR-010).</param>
/// <param name="TaskMessageId">Il messaggio <c>task</c> che il turno sta lavorando, se c'è.</param>
/// <param name="WorkspaceRoot">La cartella di lavoro dell'agente in questo turno: i tool sui file restano lì dentro (la imposta il Runner, mai l'agente).</param>
public sealed record AgentSession(
    Guid SessionId,
    AgentIdentity Identity,
    string TraceId,
    string SpanId,
    string CorrelationId,
    TrustLevel Trust,
    string BusToken,
    string? TaskMessageId = null,
    string? WorkspaceRoot = null);
