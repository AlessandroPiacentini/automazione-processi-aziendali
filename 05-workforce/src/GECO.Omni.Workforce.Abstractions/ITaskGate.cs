namespace GECO.Omni.Workforce;

/// <summary>Un task nuovo che chiede di partire su questo nodo.</summary>
/// <param name="TaskId">Id del messaggio <c>task</c> (è anche l'id del task nello Scheduler).</param>
/// <param name="Tenant">Tenant.</param>
/// <param name="AgentId">Agente che lo esegue.</param>
/// <param name="Requirements">Capacità richieste al nodo (<c>requisiti</c> del manifest).</param>
/// <param name="PreferredNodes">Nodi preferiti.</param>
/// <param name="OnOffline"><c>wake_or_queue</c>, <c>queue</c> o <c>ask_ceo</c>.</param>
/// <param name="Sla">Entro quanto deve partire, se il manifest lo dice.</param>
public sealed record TaskAdmissionRequest(string TaskId, string Tenant, string AgentId, IReadOnlyList<string> Requirements, IReadOnlyList<string> PreferredNodes, string OnOffline, TimeSpan? Sla);

/// <summary>La decisione del cancello.</summary>
/// <param name="Outcome">Cosa fare del task.</param>
/// <param name="RetryAfter">Per <see cref="TaskAdmissionOutcome.Wait"/>: fra quanto riproporlo.</param>
/// <param name="Reason">Per <see cref="TaskAdmissionOutcome.Reject"/>: perché non si può eseguire.</param>
/// <param name="NodeId">Per <see cref="TaskAdmissionOutcome.Admit"/>: il nodo remoto su cui eseguire (<c>null</c> = questo processo).</param>
public sealed record TaskAdmission(TaskAdmissionOutcome Outcome, TimeSpan RetryAfter = default, string? Reason = null, string? NodeId = null)
{
    /// <summary>Il task può partire adesso su questo nodo.</summary>
    public static TaskAdmission Admit { get; } = new(TaskAdmissionOutcome.Admit);

    /// <summary>Il task parte adesso sul nodo remoto indicato.</summary>
    public static TaskAdmission AdmitOn(string nodeId) => new(TaskAdmissionOutcome.Admit, default, null, nodeId);

    /// <summary>Non ancora: il messaggio resta in coda e si riprova.</summary>
    public static TaskAdmission Wait(TimeSpan retryAfter) => new(TaskAdmissionOutcome.Wait, retryAfter);

    /// <summary>Mai su questo nodo (o mai in assoluto): il task fallisce con questo motivo.</summary>
    public static TaskAdmission Reject(string reason) => new(TaskAdmissionOutcome.Reject, default, reason);
}

/// <summary>Cosa fare di un task.</summary>
public enum TaskAdmissionOutcome
{
    /// <summary>Parte adesso.</summary>
    Admit,

    /// <summary>Aspetta.</summary>
    Wait,

    /// <summary>Fallisce.</summary>
    Reject,
}

/// <summary>
/// Il cancello fra il Runner e lo Scheduler (Fase 2): prima di avviare un task <b>nuovo</b> il Runner chiede se può girare adesso su questo nodo, e a task chiuso lo dice.
/// Senza cancello (<c>null</c>, impostazione di Fase 1) ogni task parte appena arriva. Le risposte ai thread già aperti non passano di qui: appartengono a un task già ammesso.
/// </summary>
public interface ITaskGate
{
    /// <summary>Può partire adesso?</summary>
    ValueTask<TaskAdmission> AdmitAsync(TaskAdmissionRequest request, CancellationToken ct = default);

    /// <summary>Il nodo remoto su cui sta il task adesso (<c>null</c> = questo processo o nessuno). Serve ai turni che riprendono un thread già aperto.</summary>
    ValueTask<string?> LocateAsync(string taskId, CancellationToken ct = default);

    /// <summary>Il task è chiuso (completato o fallito): libera lo slot del nodo.</summary>
    ValueTask ClosedAsync(string taskId, bool success, string? note, CancellationToken ct = default);
}
