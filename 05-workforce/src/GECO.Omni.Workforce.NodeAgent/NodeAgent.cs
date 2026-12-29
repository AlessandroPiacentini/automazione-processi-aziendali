using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace GECO.Omni.Workforce.NodeAgent;

/// <summary>Esito dell'esecuzione di un task.</summary>
/// <param name="Success">Riuscito.</param>
/// <param name="Note">Motivazione, se fallito.</param>
public sealed record TaskOutcome(bool Success, string? Note = null);

/// <summary>Il Runner usa questo per salvare i checkpoint: un requeue ripartirà da lì.</summary>
public interface ITaskReporter
{
    /// <summary>Salva lo stato da cui il task può ripartire.</summary>
    ValueTask CheckpointAsync(string checkpoint, CancellationToken ct = default);
}

/// <summary>Esegue un task sul nodo (in produzione: il Runner con Claude Code; nei test: un finto).</summary>
public interface ITaskExecutor
{
    /// <summary>Esegue. Deve rispettare <paramref name="ct"/>: viene annullato se il control plane toglie il task al nodo.</summary>
    Task<TaskOutcome> ExecuteAsync(NodeTaskAssignment task, ITaskReporter reporter, CancellationToken ct);
}

/// <summary>Verifica quali capacità il nodo ha davvero (<c>claude --version</c>, ffmpeg, Chrome…).</summary>
public interface ICapabilityProbe
{
    /// <summary>Le capacità presenti adesso.</summary>
    ValueTask<IReadOnlyList<string>> DetectAsync(CancellationToken ct);
}

/// <summary>Dove un turno pubblica i suoi eventi (il Node Agent li manda al control plane).</summary>
public interface IRunEventSink
{
    /// <summary>Pubblica gli eventi, in ordine.</summary>
    ValueTask PostAsync(string runId, IReadOnlyList<AgentRunEvent> events, CancellationToken ct = default);
}

/// <summary>Esegue i comandi del control plane sul nodo (turni di Claude Code, worktree, Wake-on-LAN).</summary>
public interface INodeCommandHandler
{
    /// <summary>I task di cui il nodo sta eseguendo un turno: l'heartbeat li dichiara.</summary>
    IReadOnlyCollection<string> ActiveTaskIds { get; }

    /// <summary>Interrompe i turni di un task che il control plane ha tolto al nodo.</summary>
    void CancelTask(string taskId);

    /// <summary>Esegue un comando. Non lancia per un errore del comando: lo riporta nel risultato.</summary>
    Task<NodeCommandResult> HandleAsync(NodeCommandEnvelope command, IRunEventSink events, CancellationToken ct);
}

/// <summary>Impostazioni dell'agente.</summary>
public sealed class NodeAgentOptions
{
    /// <summary>Task in parallelo (non oltre <c>sessioni_parallele</c> del manifest: lo Scheduler non ne assegna di più).</summary>
    public int MaxParallelTasks { get; init; } = 1;

    /// <summary>Attesa massima di una poll.</summary>
    public int PollWaitSeconds { get; init; } = NodeProtocol.MaxPollWaitSeconds;

    /// <summary>Pausa fra un tentativo e il successivo se il control plane non è raggiungibile (cresce fino a <see cref="MaxBackoff"/>).</summary>
    public TimeSpan MinBackoff { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>Pausa massima fra i tentativi.</summary>
    public TimeSpan MaxBackoff { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Falso per un nodo che esegue solo comandi: non chiede task alla poll.</summary>
    public bool AcceptTasks { get; init; } = true;

    /// <summary>Intervallo di heartbeat al posto di quello indicato dal control plane (test).</summary>
    public TimeSpan? HeartbeatInterval { get; init; }

    /// <summary>Pausa quando il nodo non è ammesso (403): il manifest potrebbe cambiare.</summary>
    public TimeSpan ForbiddenRetry { get; init; } = TimeSpan.FromMinutes(1);
}

/// <summary>
/// Il Node Agent (doc 06 §3, ADR-012): si registra con le capacità <b>rilevate</b>, manda l'heartbeat, chiede lavoro e lo esegue.
/// Se il control plane dice che il nodo non è più registrato (409) interrompe tutto ciò che sta eseguendo e si ri-registra: i suoi task sono già
/// stati rimessi in coda e un'esecuzione ulteriore sarebbe un duplicato. Lo stesso vale per i task che l'heartbeat dichiara non più suoi.
/// Se la rete cade i task in corso continuano; il loro esito, se nel frattempo il control plane li ha ripresi (409), viene scartato.
/// </summary>
public sealed class NodeAgent
{
    private readonly NodeAgentClient _client;
    private readonly ITaskExecutor _executor;
    private readonly ICapabilityProbe _probe;
    private readonly NodeAgentOptions _options;
    private readonly INodeCommandHandler? _commands;
    private readonly ILogger _log;
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _running = new(StringComparer.Ordinal);
    private volatile bool _drain;

    /// <summary>Crea l'agente.</summary>
    public NodeAgent(NodeAgentClient client, ITaskExecutor executor, ICapabilityProbe probe, NodeAgentOptions? options = null, ILogger? log = null, INodeCommandHandler? commands = null)
    {
        _commands = commands;
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _executor = executor ?? throw new ArgumentNullException(nameof(executor));
        _probe = probe ?? throw new ArgumentNullException(nameof(probe));
        _options = options ?? new NodeAgentOptions();
        _log = log ?? NullLogger.Instance;
    }

    /// <summary>I task in esecuzione adesso.</summary>
    public IReadOnlyList<string> RunningTaskIds => [.. _running.Keys.Concat(_commands?.ActiveTaskIds ?? [])];

    /// <summary>Gira finché <paramref name="ct"/> non viene annullato. Lancia <see cref="NodeAuthenticationException"/> se la chiave è rifiutata.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var heartbeatSeconds = await RegisterAsync(ct).ConfigureAwait(false);
                using var session = CancellationTokenSource.CreateLinkedTokenSource(ct);
                var heartbeat = HeartbeatLoopAsync(heartbeatSeconds, session);
                var poll = PollLoopAsync(session.Token);
                await Task.WhenAny(heartbeat, poll).ConfigureAwait(false);
                await session.CancelAsync().ConfigureAwait(false);
                try { await Task.WhenAll(heartbeat, poll).ConfigureAwait(false); }
                catch (OperationCanceledException) { /* previsto: la sessione è finita */ }
                if (ct.IsCancellationRequested)
                    break;
                // Sessione persa (409 o errore): niente va avanti da solo, si riparte dalla registrazione.
                CancelAll();
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // chiusura richiesta: non è un errore
        }
        finally
        {
            CancelAll();
        }
    }

    private async Task<int> RegisterAsync(CancellationToken ct)
    {
        var backoff = _options.MinBackoff;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var caps = await _probe.DetectAsync(ct).ConfigureAwait(false);
                var (result, response) = await _client.RegisterAsync(caps, ct).ConfigureAwait(false);
                if (result == CallResult.Ok && response is not null)
                {
                    _drain = false;
                    _log.LogInformation("Nodo registrato con {Count} capacità.", caps.Count);
                    return Math.Max(1, response.HeartbeatSeconds);
                }
                _log.LogWarning("Registrazione rifiutata ({Result}): riprovo fra {Delay}.", result, _options.ForbiddenRetry);
                await Task.Delay(_options.ForbiddenRetry, ct).ConfigureAwait(false);
            }
            catch (HttpRequestException ex)
            {
                _log.LogWarning("Control plane non raggiungibile ({Message}): riprovo fra {Delay}.", ex.Message, backoff);
                await Task.Delay(backoff, ct).ConfigureAwait(false);
                backoff = TimeSpan.FromTicks(Math.Min(backoff.Ticks * 2, _options.MaxBackoff.Ticks));
            }
        }
    }

    private async Task HeartbeatLoopAsync(int seconds, CancellationTokenSource session)
    {
        using var timer = new PeriodicTimer(_options.HeartbeatInterval ?? TimeSpan.FromSeconds(seconds));
        while (await timer.WaitForNextTickAsync(session.Token).ConfigureAwait(false))
        {
            try
            {
                var (result, response) = await _client.HeartbeatAsync(RunningTaskIds, session.Token).ConfigureAwait(false);
                if (result != CallResult.Ok || response is null)
                {
                    _log.LogWarning("Heartbeat non accettato ({Result}): mi ri-registro.", result);
                    return;
                }
                _drain = response.Drain;
                foreach (var id in response.CancelTaskIds)
                {
                    _commands?.CancelTask(id);
                    if (_running.TryGetValue(id, out var cts))
                    {
                        _log.LogWarning("Il control plane ha tolto il task {Task} a questo nodo: lo interrompo.", id);
                        await cts.CancelAsync().ConfigureAwait(false);
                    }
                }
            }
            catch (HttpRequestException ex)
            {
                // Un heartbeat perso non è la fine: dopo tre il control plane dà il nodo per caduto e il prossimo risponde 409.
                _log.LogWarning("Heartbeat non riuscito: {Message}", ex.Message);
            }
        }
    }

    private async Task PollLoopAsync(CancellationToken ct)
    {
        var backoff = _options.MinBackoff;
        while (!ct.IsCancellationRequested)
        {
            // Un nodo solo-comandi chiede sempre; uno che accetta task smette di chiederli quando è pieno o in drain.
            var wantTasks = _options.AcceptTasks && !_drain && _running.Count < _options.MaxParallelTasks;
            if (!wantTasks && _commands is null)
            {
                await Task.Delay(TimeSpan.FromSeconds(1), ct).ConfigureAwait(false);
                continue;
            }
            try
            {
                var (result, response) = await _client.PollAsync(_options.PollWaitSeconds, wantTasks, ct).ConfigureAwait(false);
                if (result != CallResult.Ok || response is null)
                    return; // stato perso: RunAsync ri-registra
                backoff = _options.MinBackoff;
                foreach (var command in response.Commands ?? [])
                    _ = RunCommandAsync(command, ct);
                foreach (var task in response.Tasks)
                {
                    if (!wantTasks || _running.Count >= _options.MaxParallelTasks)
                        break;
                    if (!_running.ContainsKey(task.TaskId))
                        _ = RunTaskAsync(task, ct);
                }
                if (response.Tasks.Count == 0 && (response.Commands?.Count ?? 0) == 0)
                    continue;
                await Task.Delay(100, ct).ConfigureAwait(false);
            }
            catch (HttpRequestException ex)
            {
                _log.LogWarning("Poll non riuscita ({Message}): riprovo fra {Delay}.", ex.Message, backoff);
                await Task.Delay(backoff, ct).ConfigureAwait(false);
                backoff = TimeSpan.FromTicks(Math.Min(backoff.Ticks * 2, _options.MaxBackoff.Ticks));
            }
        }
    }

    private async Task RunTaskAsync(NodeTaskAssignment task, CancellationToken sessionCt)
    {
        using var cts = new CancellationTokenSource();
        if (!_running.TryAdd(task.TaskId, cts))
            return;
        try
        {
            if (await _client.StartedAsync(task.TaskId, sessionCt).ConfigureAwait(false) != CallResult.Ok)
                return; // il control plane non lo considera più nostro: non si esegue
            TaskOutcome outcome;
            try
            {
                outcome = await _executor.ExecuteAsync(task, new Reporter(_client, task.TaskId), cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return; // tolto al nodo o nodo in chiusura: l'esito non spetta a noi
            }
            catch (Exception ex)
            {
                _log.LogError("Il task {Task} è fallito: {Type}", task.TaskId, ex.GetType().Name); // niente stack né messaggio: potrebbero contenere dati del task
                outcome = new TaskOutcome(false, "errore dell'esecutore: " + ex.GetType().Name);
            }
            if (cts.IsCancellationRequested)
                return;
            if (await _client.FinishedAsync(task.TaskId, outcome.Success, outcome.Note, sessionCt).ConfigureAwait(false) == CallResult.Conflict)
                _log.LogWarning("Esito del task {Task} scartato: il control plane l'aveva già ripreso.", task.TaskId);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            _log.LogWarning("Task {Task}: comunicazione interrotta ({Type}).", task.TaskId, ex.GetType().Name);
        }
        finally
        {
            _running.TryRemove(task.TaskId, out _);
        }
    }

    private async Task RunCommandAsync(NodeCommandEnvelope command, CancellationToken sessionCt)
    {
        NodeCommandResult result;
        try
        {
            result = await _commands!.HandleAsync(command, new Sink(_client), sessionCt).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return; // sessione persa o chiusura: nessuno aspetta più la risposta
        }
        catch (Exception ex)
        {
            _log.LogError("Il comando {Kind} è fallito: {Type}", command.Kind, ex.GetType().Name); // niente messaggio: potrebbe contenere dati del task
            result = new NodeCommandResult(false, "errore del nodo: " + ex.GetType().Name);
        }

        try
        {
            await _client.PostCommandResultAsync(command.CommandId, result, sessionCt).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            _log.LogWarning("Risposta al comando {Kind} non consegnata ({Type}).", command.Kind, ex.GetType().Name);
        }
    }

    private sealed class Sink(NodeAgentClient client) : IRunEventSink
    {
        public async ValueTask PostAsync(string runId, IReadOnlyList<AgentRunEvent> events, CancellationToken ct = default) =>
            await client.PostEventsAsync(runId, events, ct).ConfigureAwait(false);
    }

    private void CancelAll()
    {
        foreach (var cts in _running.Values)
        {
            try { cts.Cancel(); }
            catch (ObjectDisposedException) { /* già finito */ }
        }
    }

    private sealed class Reporter(NodeAgentClient client, string taskId) : ITaskReporter
    {
        public async ValueTask CheckpointAsync(string checkpoint, CancellationToken ct = default) =>
            await client.CheckpointAsync(taskId, checkpoint, ct).ConfigureAwait(false);
    }
}
