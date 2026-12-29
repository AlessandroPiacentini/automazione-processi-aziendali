using GECO.Omni.Workforce.Scheduling;

namespace GECO.Omni.Workforce.ControlPlane;

/// <summary>
/// Il cancello del Runner su questo nodo (Fase 2): un task nuovo viene registrato nello Scheduler, che lo assegna a un nodo adatto; il Runner lo esegue solo
/// quando è assegnato <b>a questo nodo</b>. Finché è in coda, in risveglio o assegnato altrove il messaggio resta sul bus e si riprova. A task chiuso lo slot si libera.
/// </summary>
public sealed class SchedulerTaskGate(GECO.Omni.Workforce.Scheduling.TaskScheduler scheduler, NodeRegistry nodes, SchedulerNotifier notifier, string localNodeId, Func<TimeSpan> localTime) : ITaskGate
{
    private static readonly TimeSpan Retry = TimeSpan.FromSeconds(5);

    /// <inheritdoc />
    public async ValueTask<TaskAdmission> AdmitAsync(TaskAdmissionRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var task = await scheduler.GetTaskAsync(request.TaskId, ct).ConfigureAwait(false);
        if (task is null)
        {
            task = await scheduler.SubmitAsync(request.TaskId, request.Tenant, request.AgentId, request.Requirements, request.PreferredNodes, OfflineOf(request.OnOffline), request.Sla, ct: ct).ConfigureAwait(false);
            // Non si aspetta il prossimo giro del ciclo (5 s): se c'è un nodo libero il task parte subito. Gli avvisi che ne derivano vanno comunque al CEO.
            await notifier.NotifyAsync(await scheduler.TickAsync(localTime(), ct).ConfigureAwait(false), ct).ConfigureAwait(false);
            task = (await scheduler.GetTaskAsync(request.TaskId, ct).ConfigureAwait(false)) ?? task;
        }
        else if (task.State is ScheduledTaskState.Queued or ScheduledTaskState.Waking)
        {
            // Il Runner lo ripropone ogni pochi secondi: un nodo comparso nel frattempo lo prende subito, senza aspettare il ciclo in background.
            await notifier.NotifyAsync(await scheduler.TickAsync(localTime(), ct).ConfigureAwait(false), ct).ConfigureAwait(false);
            task = (await scheduler.GetTaskAsync(request.TaskId, ct).ConfigureAwait(false)) ?? task;
        }

        switch (task.State)
        {
            case ScheduledTaskState.Assigned or ScheduledTaskState.Running when task.NodeId == localNodeId:
                if (task.State == ScheduledTaskState.Assigned)
                    await scheduler.StartedAsync(task.Id, ct).ConfigureAwait(false);
                return TaskAdmission.Admit;
            case ScheduledTaskState.Assigned or ScheduledTaskState.Running when task.NodeId is { } remote && nodes.Find(remote) is { IsReachable: true }:
                // Un nodo remoto: il turno gira lì (Claude Code sul nodo, tutto il resto qui).
                if (task.State == ScheduledTaskState.Assigned)
                    await scheduler.StartedAsync(task.Id, ct).ConfigureAwait(false);
                return TaskAdmission.AdmitOn(remote);
            case ScheduledTaskState.Failed or ScheduledTaskState.Cancelled:
                return TaskAdmission.Reject(task.Note ?? "il compito non può essere eseguito");
            case ScheduledTaskState.Completed:
                return TaskAdmission.Reject("il compito risulta già concluso");
            default:
                return TaskAdmission.Wait(Retry); // in coda, in risveglio o assegnato a un altro nodo
        }
    }

    /// <inheritdoc />
    public async ValueTask<string?> LocateAsync(string taskId, CancellationToken ct = default)
    {
        var task = await scheduler.GetTaskAsync(taskId, ct).ConfigureAwait(false);
        return task is { State: ScheduledTaskState.Assigned or ScheduledTaskState.Running, NodeId: { } node } && node != localNodeId ? node : null;
    }

    /// <inheritdoc />
    public async ValueTask ClosedAsync(string taskId, bool success, string? note, CancellationToken ct = default) =>
        await scheduler.FinishedAsync(taskId, success, note is { Length: > 300 } n ? n[..300] : note, ct).ConfigureAwait(false);

    private static OfflineAction OfflineOf(string wire) => wire switch { "queue" => OfflineAction.Queue, "ask_ceo" => OfflineAction.AskCeo, _ => OfflineAction.WakeOrQueue };
}
