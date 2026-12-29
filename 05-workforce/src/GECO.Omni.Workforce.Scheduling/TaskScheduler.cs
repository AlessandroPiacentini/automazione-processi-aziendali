using System.Text.Json;

namespace GECO.Omni.Workforce.Scheduling;

/// <summary>Cosa è successo in un giro dello Scheduler: chi chiama avvisa il CEO e gli agenti.</summary>
/// <param name="Assigned">Task appena assegnati a un nodo (da mandare al Node Agent).</param>
/// <param name="Requeued">Task rimessi in coda perché il loro nodo è caduto.</param>
/// <param name="SlaBreached">Task la cui scadenza SLA è passata senza che partissero (escalation al responsabile + avviso al CEO).</param>
/// <param name="Failed">Task falliti (non assegnabili o troppi tentativi).</param>
/// <param name="AskCeo">Task che chiedono al CEO se accendere un nodo.</param>
/// <param name="WokenNodes">Nodi per cui è partito un Wake-on-LAN.</param>
public sealed record SchedulingReport(
    IReadOnlyList<ScheduledTask> Assigned,
    IReadOnlyList<ScheduledTask> Requeued,
    IReadOnlyList<ScheduledTask> SlaBreached,
    IReadOnlyList<ScheduledTask> Failed,
    IReadOnlyList<(ScheduledTask Task, IReadOnlyList<string> Candidates)> AskCeo,
    IReadOnlyList<string> WokenNodes);

/// <summary>
/// Lo Scheduler (doc 06): tiene i task in coda su storage persistente, li assegna ai nodi con <see cref="PlacementPlanner"/>, sveglia i nodi spenti,
/// rimette in coda i task di un nodo caduto ripartendo dal checkpoint, e segnala le scadenze SLA. Ogni transizione è un evento di audit (doc 06 §6).
/// Lo stato dei nodi e dei lock è in memoria: al riavvio i nodi si ri-registrano e i task già assegnati vengono ricondotti in coda da <see cref="RecoverAsync"/>.
/// </summary>
public sealed class TaskScheduler
{
    /// <summary>Quanto si aspetta un nodo svegliato prima di considerare fallito il risveglio (doc 06 §4: 5 minuti).</summary>
    public static readonly TimeSpan WakeTimeout = TimeSpan.FromMinutes(5);

    /// <summary>Risvegli tentati per task prima di accodarlo senza altri tentativi.</summary>
    public const int MaxWakeAttempts = 2;

    /// <summary>Assegnazioni dopo le quali un task che continua a perdere il nodo viene dichiarato fallito.</summary>
    public const int MaxAttempts = 3;

    /// <summary>Scadenza del lease del browser: tre rinnovi.</summary>
    public static readonly TimeSpan LeaseTtl = LeaseTable.RenewInterval * 3;

    /// <summary>Un nodo è caduto (heartbeat persi o disconnessione): chi tiene comandi o turni su quel nodo deve rinunciarci.</summary>
    public event Action<string>? NodeDown;

    private readonly ITaskStore _tasks;
    private readonly NodeRegistry _nodes;
    private readonly LeaseTable _leases;
    private readonly IWakeSender _wake;
    private readonly IWorkforceAudit _audit;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private readonly Func<string, bool>? _isInternalDepartment;

    /// <summary>Crea lo Scheduler.</summary>
    public TaskScheduler(ITaskStore tasks, NodeRegistry nodes, LeaseTable leases, IWakeSender wake, IWorkforceAudit audit, TimeProvider? time = null, Func<string, bool>? isInternalDepartment = null)
    {
        _isInternalDepartment = isInternalDepartment;
        _tasks = tasks ?? throw new ArgumentNullException(nameof(tasks));
        _nodes = nodes ?? throw new ArgumentNullException(nameof(nodes));
        _leases = leases ?? throw new ArgumentNullException(nameof(leases));
        _wake = wake ?? throw new ArgumentNullException(nameof(wake));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _time = time ?? TimeProvider.System;
    }

    /// <summary>Mette un task in coda. Un id già presente non lo duplica (restituisce quello esistente).</summary>
    public async ValueTask<ScheduledTask> SubmitAsync(string id, string tenant, string agentId, IReadOnlyList<string> requirements, IReadOnlyList<string>? preferredNodes = null,
        OfflineAction onOffline = OfflineAction.WakeOrQueue, TimeSpan? sla = null, bool isLong = false, bool urgent = false, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        var now = _time.GetUtcNow();
        var task = new ScheduledTask(id, tenant, agentId, requirements, preferredNodes ?? [], ToWire(onOffline), isLong, urgent, ScheduledTaskState.Queued, null, 0, 0, null,
            now, now + (sla ?? PlacementPlanner.DefaultSla), null, null, now, null);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!await _tasks.AddAsync(task, ct).ConfigureAwait(false))
                return (await _tasks.GetAsync(id, ct).ConfigureAwait(false))!;
            await AuditAsync(task, "task.queued", "ok", new { requirements, sla = task.SlaDeadline }, ct).ConfigureAwait(false);
            return task;
        }
        finally { _gate.Release(); }
    }

    /// <summary>Un giro: nodi caduti, lease scaduti, risvegli, assegnazioni, SLA.</summary>
    /// <param name="localTime">Ora locale del CEO (fasce di silenzio dei nodi).</param>
    /// <param name="ct">Annullamento.</param>
    public async ValueTask<SchedulingReport> TickAsync(TimeSpan localTime, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var now = _time.GetUtcNow();
            List<ScheduledTask> assigned = [], requeued = [], breached = [], failed = [];
            List<(ScheduledTask, IReadOnlyList<string>)> ask = [];
            List<string> woken = [];

            foreach (var down in _nodes.Sweep(now))
            {
                requeued.AddRange(await InterruptNodeAsync(down.Id, "node.down", ct).ConfigureAwait(false));
                NodeDown?.Invoke(down.Id);
            }
            _leases.ExpireDue(now);

            var waiting = await _tasks.ListAsync([ScheduledTaskState.Queued, ScheduledTaskState.Waking], ct).ConfigureAwait(false);
            foreach (var original in waiting)
            {
                var task = original;
                if (task.State == ScheduledTaskState.Waking)
                {
                    var target = _nodes.Find(task.NodeId ?? string.Empty);
                    if (target is { IsReachable: true } || now - (task.WakeRequestedAt ?? now) >= WakeTimeout)
                    {
                        task = await SaveAsync(task with { State = ScheduledTaskState.Queued, NodeId = null, UpdatedAt = now, Note = target is { IsReachable: true } ? "nodo sveglio" : "risveglio scaduto" }, ct).ConfigureAwait(false);
                        await AuditAsync(task, "task.wake_done", target is { IsReachable: true } ? "ok" : "timeout", new { node = original.NodeId }, ct).ConfigureAwait(false);
                    }
                    else
                    {
                        continue;
                    }
                }

                var offline = task.WakeAttempts >= MaxWakeAttempts && FromWire(task.OnOffline) == OfflineAction.WakeOrQueue ? OfflineAction.Queue : FromWire(task.OnOffline);
                var request = new PlacementRequest(task.AgentId, task.Tenant, task.Requirements, task.PreferredNodes, offline, task.SlaDeadline - now, task.Long, task.Urgent, _isInternalDepartment?.Invoke(task.Tenant) ?? false);
                switch (PlacementPlanner.Decide(request, _nodes.Snapshot(), localTime))
                {
                    case AssignTo a when TryReserve(a.NodeId, task):
                        task = await SaveAsync(task with { State = ScheduledTaskState.Assigned, NodeId = a.NodeId, Attempts = task.Attempts + 1, UpdatedAt = now, Note = null }, ct).ConfigureAwait(false);
                        await AuditAsync(task, AuditEventTypes.TaskAssigned, "ok", new { node = a.NodeId, attempt = task.Attempts, checkpoint = task.Checkpoint is not null }, ct).ConfigureAwait(false);
                        assigned.Add(task);
                        break;

                    case WakeNode w:
                        await _audit.AppendAsync(Event(task, "node.wake", "ok", new { node = w.NodeId, via = w.ViaNodeId }), ct).ConfigureAwait(false);
                        if (await TrySendWakeAsync(w.NodeId, ct).ConfigureAwait(false))
                        {
                            task = await SaveAsync(task with { State = ScheduledTaskState.Waking, NodeId = w.NodeId, WakeAttempts = task.WakeAttempts + 1, WakeRequestedAt = now, UpdatedAt = now, Note = "in risveglio" }, ct).ConfigureAwait(false);
                            woken.Add(w.NodeId);
                        }
                        else
                        {
                            task = await SaveAsync(task with { WakeAttempts = task.WakeAttempts + 1, UpdatedAt = now, Note = "invio Wake-on-LAN non riuscito" }, ct).ConfigureAwait(false);
                        }
                        break;

                    case AskCeoToWake q when task.EscalatedAt is null:
                        task = await SaveAsync(task with { EscalatedAt = now, UpdatedAt = now, Note = "chiesto al CEO di accendere un nodo" }, ct).ConfigureAwait(false);
                        ask.Add((task, q.CandidateNodes));
                        break;

                    case Unplaceable u:
                        task = await SaveAsync(task with { State = ScheduledTaskState.Failed, UpdatedAt = now, Note = u.Reason }, ct).ConfigureAwait(false);
                        await AuditAsync(task, AuditEventTypes.TaskFailed, "error", new { reason = u.Reason }, ct).ConfigureAwait(false);
                        failed.Add(task);
                        continue;
                }

                if (task.State == ScheduledTaskState.Queued && now >= task.SlaDeadline && !IsEscalated(task, ask))
                {
                    task = await SaveAsync(task with { EscalatedAt = now, UpdatedAt = now }, ct).ConfigureAwait(false);
                    await AuditAsync(task, "task.sla_breached", "error", new { sla = task.SlaDeadline, note = task.Note }, ct).ConfigureAwait(false);
                    breached.Add(task);
                }
            }
            return new SchedulingReport(assigned, requeued, breached, failed, ask, woken);
        }
        finally { _gate.Release(); }
    }

    /// <summary>I task non conclusi (in coda, in risveglio, assegnati, in esecuzione).</summary>
    public ValueTask<IReadOnlyList<ScheduledTask>> ListActiveAsync(CancellationToken ct = default) =>
        _tasks.ListAsync([ScheduledTaskState.Queued, ScheduledTaskState.Waking, ScheduledTaskState.Assigned, ScheduledTaskState.Running], ct);

    /// <summary>
    /// Il CEO chiede di svegliare un nodo (risposta a un <c>ask_ceo</c>). Il Wake-on-LAN parte solo se il nodo è tra quelli attivi dei manifest, ha un MAC e non è già raggiungibile.
    /// Restituisce il testo da mostrare al CEO. L'azione è un evento di audit.
    /// </summary>
    public async ValueTask<string> WakeNodeAsync(string nodeId, CancellationToken ct = default)
    {
        var node = _nodes.Find(nodeId);
        if (node is null || !node.Manifest.IsActive)
            return $"Nodo {nodeId} sconosciuto o sospeso.";
        if (node.IsReachable)
            return $"{nodeId} è già acceso.";
        var sent = await TrySendWakeAsync(nodeId, ct).ConfigureAwait(false);
        await _audit.AppendAsync(new WorkforceAuditEvent(node.Manifest.TenantAmmessi.FirstOrDefault() ?? "personale", "ceo", "node.wake", "node", nodeId,
            Data: JsonSerializer.SerializeToElement(new { sent }), Outcome: sent ? "ok" : "error"), ct).ConfigureAwait(false);
        return sent ? $"Pacchetto di risveglio inviato a {nodeId}: lo scheduler lo userà appena è online." : $"Non riesco a svegliare {nodeId}: manca il Wake-on-LAN nel manifest o l'invio è fallito.";
    }

    /// <summary>Un task per id.</summary>
    public ValueTask<ScheduledTask?> GetTaskAsync(string taskId, CancellationToken ct = default) => _tasks.GetAsync(taskId, ct);

    /// <summary>I task assegnati al nodo e non ancora avviati (la consegna al nodo è idempotente: finché non parte, la <c>poll</c> li ripropone).</summary>
    public async ValueTask<IReadOnlyList<ScheduledTask>> AssignedToAsync(string nodeId, CancellationToken ct = default) =>
        [.. (await _tasks.ListAsync([ScheduledTaskState.Assigned], ct).ConfigureAwait(false)).Where(t => t.NodeId == nodeId)];

    /// <summary>
    /// Fra i task che il nodo dice di eseguire, quelli che il control plane non considera più suoi (rimessi in coda, annullati, finiti, assegnati altrove):
    /// il nodo deve interromperli, altrimenti lo stesso task girerebbe due volte.
    /// </summary>
    public async ValueTask<IReadOnlyList<string>> StaleOnNodeAsync(string nodeId, IEnumerable<string> runningTaskIds, CancellationToken ct = default)
    {
        var stale = new List<string>();
        foreach (var id in runningTaskIds.Distinct(StringComparer.Ordinal))
        {
            var t = await _tasks.GetAsync(id, ct).ConfigureAwait(false);
            if (t is null || t.NodeId != nodeId || t.State is not (ScheduledTaskState.Assigned or ScheduledTaskState.Running))
                stale.Add(id);
        }
        return stale;
    }

    /// <summary>Il nodo ha avviato il task.</summary>
    public async ValueTask StartedAsync(string taskId, CancellationToken ct = default) =>
        await TransitionAsync(taskId, t => t.State == ScheduledTaskState.Assigned ? t with { State = ScheduledTaskState.Running } : null, "task.started", ct).ConfigureAwait(false);

    /// <summary>Il Runner ha salvato un checkpoint: un requeue ripartirà da qui.</summary>
    public async ValueTask CheckpointAsync(string taskId, string checkpoint, CancellationToken ct = default) =>
        await TransitionAsync(taskId, t => t.State is ScheduledTaskState.Assigned or ScheduledTaskState.Running ? t with { Checkpoint = checkpoint } : null, "task.checkpoint", ct).ConfigureAwait(false);

    /// <summary>Il task è finito sul nodo: libera slot e lock.</summary>
    public async ValueTask FinishedAsync(string taskId, bool success, string? note = null, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var task = await _tasks.GetAsync(taskId, ct).ConfigureAwait(false);
            if (task is null || task.IsTerminal)
                return;
            ReleaseResources(task);
            task = await SaveAsync(task with { State = success ? ScheduledTaskState.Completed : ScheduledTaskState.Failed, UpdatedAt = _time.GetUtcNow(), Note = note }, ct).ConfigureAwait(false);
            await AuditAsync(task, success ? AuditEventTypes.TaskCompleted : AuditEventTypes.TaskFailed, success ? "ok" : "error", new { node = task.NodeId, note }, ct).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    /// <summary>Annullamento dal CEO.</summary>
    public async ValueTask CancelAsync(string taskId, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var task = await _tasks.GetAsync(taskId, ct).ConfigureAwait(false);
            if (task is null || task.IsTerminal)
                return;
            ReleaseResources(task);
            task = await SaveAsync(task with { State = ScheduledTaskState.Cancelled, UpdatedAt = _time.GetUtcNow() }, ct).ConfigureAwait(false);
            await AuditAsync(task, "task.cancelled", "ok", new { }, ct).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    /// <summary>Un nodo si è disconnesso (o ha perso la connessione): i suoi task tornano in coda dal checkpoint.</summary>
    public async ValueTask<IReadOnlyList<ScheduledTask>> NodeLostAsync(string nodeId, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var interrupted = await InterruptNodeAsync(nodeId, "node.lost", ct).ConfigureAwait(false);
            NodeDown?.Invoke(nodeId);
            return interrupted;
        }
        finally { _gate.Release(); }
    }

    /// <summary>
    /// All'avvio del control plane lo stato dei nodi è vuoto: ciò che risultava assegnato o in esecuzione non ha più un nodo registrato e torna in coda
    /// (un nodo che si ri-registra non conserva sessioni).
    /// </summary>
    public async ValueTask<IReadOnlyList<ScheduledTask>> RecoverAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var result = new List<ScheduledTask>();
            foreach (var t in await _tasks.ListAsync([ScheduledTaskState.Assigned, ScheduledTaskState.Running, ScheduledTaskState.Waking], ct).ConfigureAwait(false))
                result.Add(await RequeueOrFailAsync(t, "riavvio del control plane", ct).ConfigureAwait(false));
            return result;
        }
        finally { _gate.Release(); }
    }

    /// <summary>Heartbeat del nodo con i task che sta eseguendo: rinnova i loro lock; un lease scaduto nel frattempo non si riprende.</summary>
    public bool Heartbeat(string nodeId, IEnumerable<string> runningTaskIds)
    {
        var now = _time.GetUtcNow();
        if (!_nodes.Heartbeat(nodeId, now))
            return false;
        foreach (var id in runningTaskIds)
        {
            foreach (var key in LeaseKeysFor(nodeId))
                _leases.Renew(key, id, LeaseTtl, now);
        }
        return true;
    }

    private IEnumerable<string> LeaseKeysFor(string nodeId) =>
        (_nodes.Find(nodeId)?.Manifest.Capacita ?? []).Where(c => c.StartsWith("chrome:", StringComparison.Ordinal)).Select(c => BrowserKey(nodeId, c));

    private static string BrowserKey(string nodeId, string chromeCapability) => $"browser:{nodeId}:{chromeCapability["chrome:".Length..]}";

    private bool TryReserve(string nodeId, ScheduledTask task)
    {
        var browser = task.Requirements.FirstOrDefault(r => r.StartsWith("chrome:", StringComparison.Ordinal));
        if (!_nodes.TryReserve(nodeId, browser is not null))
            return false;
        if (browser is not null && _leases.TryAcquire(BrowserKey(nodeId, browser), Math.Max(1, _nodes.Find(nodeId)!.Manifest.Limiti.SessioniBrowserParallele), task.Id, LeaseTtl, _time.GetUtcNow()) is null)
        {
            _nodes.Release(nodeId, true);
            return false;
        }
        return true;
    }

    private void ReleaseResources(ScheduledTask task)
    {
        if (task.NodeId is null || task.State is not (ScheduledTaskState.Assigned or ScheduledTaskState.Running))
            return;
        _nodes.Release(task.NodeId, task.Requirements.Any(r => r.StartsWith("chrome:", StringComparison.Ordinal)));
        _leases.ReleaseAll(task.Id);
    }

    private async ValueTask<List<ScheduledTask>> InterruptNodeAsync(string nodeId, string reason, CancellationToken ct)
    {
        var result = new List<ScheduledTask>();
        foreach (var t in await _tasks.ListAsync([ScheduledTaskState.Assigned, ScheduledTaskState.Running, ScheduledTaskState.Waking], ct).ConfigureAwait(false))
        {
            if (t.NodeId != nodeId)
                continue;
            if (t.State != ScheduledTaskState.Waking)
                _leases.ReleaseAll(t.Id); // lo slot del nodo è già stato azzerato da Sweep/lost
            if (reason == "node.lost" && t.State != ScheduledTaskState.Waking)
                _nodes.Release(nodeId, t.Requirements.Any(r => r.StartsWith("chrome:", StringComparison.Ordinal)));
            result.Add(await RequeueOrFailAsync(t, reason, ct).ConfigureAwait(false));
        }
        return result;
    }

    private async ValueTask<ScheduledTask> RequeueOrFailAsync(ScheduledTask t, string reason, CancellationToken ct)
    {
        var now = _time.GetUtcNow();
        await AuditAsync(t, "task.interrupted", "error", new { node = t.NodeId, reason, checkpoint = t.Checkpoint is not null }, ct).ConfigureAwait(false);
        if (t.Attempts >= MaxAttempts)
        {
            var failed = await SaveAsync(t with { State = ScheduledTaskState.Failed, UpdatedAt = now, Note = $"interrotto {t.Attempts} volte ({reason})" }, ct).ConfigureAwait(false);
            await AuditAsync(failed, AuditEventTypes.TaskFailed, "error", new { reason = failed.Note }, ct).ConfigureAwait(false);
            return failed;
        }
        var queued = await SaveAsync(t with { State = ScheduledTaskState.Queued, NodeId = null, EscalatedAt = null, UpdatedAt = now, Note = $"rimesso in coda: {reason}" }, ct).ConfigureAwait(false);
        await AuditAsync(queued, "task.requeued", "ok", new { reason, fromCheckpoint = queued.Checkpoint is not null, attempt = queued.Attempts }, ct).ConfigureAwait(false);
        return queued;
    }

    private async ValueTask TransitionAsync(string taskId, Func<ScheduledTask, ScheduledTask?> change, string auditType, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var task = await _tasks.GetAsync(taskId, ct).ConfigureAwait(false);
            if (task is null || change(task) is not { } next)
                return;
            next = await SaveAsync(next with { UpdatedAt = _time.GetUtcNow() }, ct).ConfigureAwait(false);
            await AuditAsync(next, auditType, "ok", new { node = next.NodeId }, ct).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    private async ValueTask<bool> TrySendWakeAsync(string nodeId, CancellationToken ct)
    {
        var wol = _nodes.Find(nodeId)?.Manifest.WakeOnLan;
        if (wol is null)
            return false;
        try
        {
            await _wake.SendAsync(wol.Mac, wol.Broadcast, wol.Via, ct).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or System.Net.Sockets.SocketException or FormatException)
        {
            return false;
        }
    }

    private static bool IsEscalated(ScheduledTask task, List<(ScheduledTask, IReadOnlyList<string>)> ask) =>
        task.EscalatedAt is not null || ask.Any(a => a.Item1.Id == task.Id);

    private async ValueTask<ScheduledTask> SaveAsync(ScheduledTask task, CancellationToken ct)
    {
        if (!await _tasks.UpdateAsync(task, ct).ConfigureAwait(false))
            throw new InvalidOperationException($"Task {task.Id} non trovato nello store.");
        return task;
    }

    private ValueTask AuditAsync(ScheduledTask task, string type, string outcome, object data, CancellationToken ct) =>
        new(_audit.AppendAsync(Event(task, type, outcome, data), ct).AsTask());

    private static WorkforceAuditEvent Event(ScheduledTask task, string type, string outcome, object data) =>
        new(task.Tenant, "system:scheduler", type, "task", task.Id, task.Id, null, JsonSerializer.SerializeToElement(data), null, null, outcome);

    private static string ToWire(OfflineAction a) => a switch { OfflineAction.Queue => "queue", OfflineAction.AskCeo => "ask_ceo", _ => "wake_or_queue" };

    private static OfflineAction FromWire(string s) => s switch { "queue" => OfflineAction.Queue, "ask_ceo" => OfflineAction.AskCeo, _ => OfflineAction.WakeOrQueue };
}
