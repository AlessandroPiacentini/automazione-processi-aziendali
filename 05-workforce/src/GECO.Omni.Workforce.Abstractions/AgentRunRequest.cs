namespace GECO.Omni.Workforce;

/// <summary>Un turno di lavoro chiesto a un <see cref="IAgentRuntime"/>.</summary>
public sealed record AgentRunRequest
{
    /// <summary>Agente e tenant per cui si esegue: li sceglie il chiamante (Runner), non l'agente.</summary>
    public required AgentIdentity Identity { get; init; }

    /// <summary>
    /// Sessione del thread (UUID). Con <see cref="ResumeSession"/> falso la sessione nasce con questo id; con vero
    /// si riprende. Il chiamante assegna l'id prima di avviare il processo, così può registrarlo per la policy
    /// prima della prima tool call (<see cref="IAgentSessionRegistry"/>).
    /// </summary>
    public required Guid SessionId { get; init; }

    /// <summary>Vero per riprendere <see cref="SessionId"/>, falso per crearla.</summary>
    public bool ResumeSession { get; init; }

    /// <summary>Il testo del task per questo turno.</summary>
    public required string Prompt { get; init; }

    /// <summary>Cartella di lavoro dell'agente (generata dal Provisioner): l'agente può scriverci.</summary>
    public required string WorkingDirectory { get; init; }

    /// <summary>
    /// Cartella con la configurazione gestita del runtime (permessi, hook, server MCP), generata dal Provisioner
    /// <b>fuori</b> da <see cref="WorkingDirectory"/> e non scrivibile dall'agente: un agente che potesse scriverla
    /// spegnerebbe i propri hook (ADR-009).
    /// </summary>
    public required string ManagedConfigDirectory { get; init; }

    /// <summary>Tool built-in del runtime ammessi per l'agente; vuoto = nessuno (default deny).</summary>
    public IReadOnlyList<string> BuiltInTools { get; init; } = [];

    /// <summary>
    /// Vero per gli agenti che usano connettori dell'account (es. Google Calendar di claude.ai): il runtime carica allora anche le
    /// impostazioni <b>dell'utente</b> (che li abilitano) ma <b>mai</b> quelle del progetto o locali, le uniche che l'agente può scrivere (ADR-011).
    /// </summary>
    public bool UseAccountConnectors { get; init; }

    /// <summary>Modello (alias del runtime, es. <c>haiku</c>, <c>sonnet</c>, <c>opus</c>); null = default del runtime.</summary>
    public string? Model { get; init; }

    /// <summary>Tempo massimo del turno.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(20);

    /// <summary>Il nodo remoto su cui eseguire il turno (<c>null</c> = questo processo).</summary>
    public string? NodeId { get; init; }

    /// <summary>Il task a cui appartiene il turno (serve a riconoscere un turno che lo Scheduler ha tolto al nodo).</summary>
    public string? TaskId { get; init; }

    /// <summary>La cartella dell'agente sul control plane: per un nodo remoto è il contenuto, non il percorso, a viaggiare.</summary>
    public string? AgentDirectory { get; init; }
}
