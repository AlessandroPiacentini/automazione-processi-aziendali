namespace GECO.Omni.Workforce;

/// <summary>
/// Il contratto HTTP fra control plane e Node Agent (ADR-012). Il nodo chiama sempre il control plane, mai il contrario (nessuna porta aperta sul nodo):
/// <c>POST /nodes/{id}/register</c>, <c>/heartbeat</c>, <c>/poll</c>, <c>/tasks/{taskId}/started|checkpoint|finished</c>, con <c>Authorization: Bearer &lt;chiave del nodo&gt;</c>.
/// </summary>
public static class NodeProtocol
{
    /// <summary>Intervallo di heartbeat suggerito ai nodi (secondi).</summary>
    public const int HeartbeatSeconds = 30;

    /// <summary>Attesa massima di una <c>poll</c> prima di rispondere a vuoto (secondi).</summary>
    public const int MaxPollWaitSeconds = 25;
}

/// <summary>Il nodo si presenta con le capacità che ha verificato davvero (non quelle dichiarate nel manifest).</summary>
/// <param name="Capabilities">Capacità rilevate.</param>
public sealed record NodeRegisterRequest(IReadOnlyList<string> Capabilities);

/// <summary>Risposta alla registrazione.</summary>
/// <param name="HeartbeatSeconds">Ogni quanto mandare l'heartbeat.</param>
public sealed record NodeRegisterResponse(int HeartbeatSeconds);

/// <summary>Heartbeat: il nodo è vivo e sta eseguendo questi task.</summary>
/// <param name="RunningTaskIds">I task in esecuzione sul nodo.</param>
public sealed record NodeHeartbeatRequest(IReadOnlyList<string> RunningTaskIds);

/// <summary>Risposta all'heartbeat.</summary>
/// <param name="Drain">Vero se il nodo non deve accettare altri task.</param>
/// <param name="CancelTaskIds">Task che il nodo sta eseguendo ma che il control plane ha già rimesso in coda, annullato o assegnato altrove: vanno interrotti (evita l'esecuzione doppia).</param>
public sealed record NodeHeartbeatResponse(bool Drain, IReadOnlyList<string> CancelTaskIds);

/// <summary>Il nodo chiede lavoro: attende fino a <paramref name="WaitSeconds"/> che ce ne sia.</summary>
/// <param name="WaitSeconds">Attesa massima (limitata a <see cref="NodeProtocol.MaxPollWaitSeconds"/>).</param>
/// <param name="WantTasks">Falso per un nodo che riceve solo comandi (il turno lo guida il control plane): i task assegnati non gli si propongono.</param>
public sealed record NodePollRequest(int WaitSeconds, bool WantTasks = true);

/// <summary>Un task assegnato al nodo.</summary>
/// <param name="TaskId">Id.</param>
/// <param name="Tenant">Tenant.</param>
/// <param name="AgentId">Agente da eseguire.</param>
/// <param name="Checkpoint">L'ultimo checkpoint, se il task riparte dopo un'interruzione.</param>
public sealed record NodeTaskAssignment(string TaskId, string Tenant, string AgentId, string? Checkpoint);

/// <summary>Risposta alla <c>poll</c>.</summary>
/// <param name="Tasks">I task da eseguire (anche già consegnati e non ancora avviati: la consegna è idempotente).</param>
/// <param name="Commands">Comandi del control plane (eseguire un turno, preparare un worktree, inviare un Wake-on-LAN…): ogni comando si consegna una volta sola.</param>
public sealed record NodePollResponse(IReadOnlyList<NodeTaskAssignment> Tasks, IReadOnlyList<NodeCommandEnvelope>? Commands = null);

/// <summary>Il Runner ha salvato un checkpoint.</summary>
/// <param name="Checkpoint">Stato da cui un requeue può ripartire.</param>
public sealed record NodeCheckpointRequest(string Checkpoint);

/// <summary>Il task è finito sul nodo.</summary>
/// <param name="Success">Esito.</param>
/// <param name="Note">Motivazione, se fallito.</param>
public sealed record NodeFinishedRequest(bool Success, string? Note);
