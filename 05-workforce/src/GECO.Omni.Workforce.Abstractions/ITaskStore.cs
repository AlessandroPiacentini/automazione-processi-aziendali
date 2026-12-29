namespace GECO.Omni.Workforce;

/// <summary>Stato di un task nello Scheduler (doc 06 §4, §6).</summary>
public enum ScheduledTaskState
{
    /// <summary>In coda: aspetta un nodo.</summary>
    Queued = 0,

    /// <summary>Si sta svegliando un nodo (Wake-on-LAN) per eseguirlo.</summary>
    Waking,

    /// <summary>Assegnato a un nodo, non ancora partito.</summary>
    Assigned,

    /// <summary>In esecuzione sul nodo.</summary>
    Running,

    /// <summary>Concluso con successo.</summary>
    Completed,

    /// <summary>Fallito (nessun nodo potrà eseguirlo, o troppi tentativi).</summary>
    Failed,

    /// <summary>Annullato dal CEO.</summary>
    Cancelled,
}

/// <summary>Un task come lo Scheduler lo conosce.</summary>
/// <param name="Id">Id del task.</param>
/// <param name="Tenant">Tenant.</param>
/// <param name="AgentId">Agente che lo esegue.</param>
/// <param name="Requirements">Capacità richieste ai nodi.</param>
/// <param name="PreferredNodes">Nodi preferiti, in ordine.</param>
/// <param name="OnOffline"><c>wake_or_queue</c>, <c>queue</c> o <c>ask_ceo</c>.</param>
/// <param name="Long">Task lungo: preferisce nodi sempre accesi.</param>
/// <param name="Urgent">Urgente: il Wake-on-LAN è ammesso anche in fascia di silenzio.</param>
/// <param name="State">Stato.</param>
/// <param name="NodeId">Nodo assegnato, se c'è.</param>
/// <param name="Attempts">Quante volte è stato assegnato (aumenta a ogni requeue).</param>
/// <param name="WakeAttempts">Quanti risvegli sono già stati tentati per questo task.</param>
/// <param name="Checkpoint">Ultimo stato noto salvato dal Runner (session id, passi, artefatti): un requeue riparte da qui.</param>
/// <param name="EnqueuedAt">Quando è entrato in coda la prima volta.</param>
/// <param name="SlaDeadline">Entro quando deve partire.</param>
/// <param name="EscalatedAt">Quando la scadenza è stata segnalata (una sola volta).</param>
/// <param name="WakeRequestedAt">Quando è stato richiesto l'ultimo risveglio.</param>
/// <param name="UpdatedAt">Ultima modifica.</param>
/// <param name="Note">Ultima motivazione (perché in coda, perché fallito).</param>
public sealed record ScheduledTask(
    string Id,
    string Tenant,
    string AgentId,
    IReadOnlyList<string> Requirements,
    IReadOnlyList<string> PreferredNodes,
    string OnOffline,
    bool Long,
    bool Urgent,
    ScheduledTaskState State,
    string? NodeId,
    int Attempts,
    int WakeAttempts,
    string? Checkpoint,
    DateTimeOffset EnqueuedAt,
    DateTimeOffset SlaDeadline,
    DateTimeOffset? EscalatedAt,
    DateTimeOffset? WakeRequestedAt,
    DateTimeOffset UpdatedAt,
    string? Note)
{
    /// <summary>Vero se il task è finito (nessuna transizione ulteriore).</summary>
    public bool IsTerminal => State is ScheduledTaskState.Completed or ScheduledTaskState.Failed or ScheduledTaskState.Cancelled;
}

/// <summary>Persistenza dei task dello Scheduler: sopravvivono al riavvio del control plane (NFR di resilienza, doc 06 §6).</summary>
public interface ITaskStore
{
    /// <summary>Inserisce il task. Falso se l'id esiste già (idempotenza).</summary>
    ValueTask<bool> AddAsync(ScheduledTask task, CancellationToken ct = default);

    /// <summary>Sostituisce il task (stesso id). Falso se non esiste.</summary>
    ValueTask<bool> UpdateAsync(ScheduledTask task, CancellationToken ct = default);

    /// <summary>Un task per id.</summary>
    ValueTask<ScheduledTask?> GetAsync(string id, CancellationToken ct = default);

    /// <summary>I task negli stati dati, dal più vecchio.</summary>
    ValueTask<IReadOnlyList<ScheduledTask>> ListAsync(IReadOnlyCollection<ScheduledTaskState> states, CancellationToken ct = default);
}
