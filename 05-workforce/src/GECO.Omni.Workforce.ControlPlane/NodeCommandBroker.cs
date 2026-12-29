using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Channels;

namespace GECO.Omni.Workforce.ControlPlane;

/// <summary>
/// Il canale dei comandi verso i nodi remoti (ADR-014). Il nodo non ha porte aperte: i comandi si mettono in coda e il nodo li ritira con la <c>poll</c>; la risposta torna con
/// <c>POST …/commands/{id}/result</c>, gli eventi di un turno con <c>POST …/runs/{id}/events</c>. Ogni comando ha un solo destinatario e si consegna una volta sola.
/// Se un nodo cade (<see cref="NodeDown"/>) i comandi in attesa falliscono e i turni in corso terminano con <see cref="AgentRunResult.NodeLost"/>: nessuno resta appeso.
/// </summary>
public sealed class NodeCommandBroker(TimeProvider? time = null)
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <summary>Quanto si aspetta la risposta di un comando che non è un turno.</summary>
    public static readonly TimeSpan DefaultCommandTimeout = TimeSpan.FromSeconds(60);

    private readonly ConcurrentDictionary<string, ConcurrentQueue<NodeCommandEnvelope>> _queues = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Pending> _pending = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Run> _runs = new(StringComparer.Ordinal);

    private sealed record Pending(string NodeId, TaskCompletionSource<NodeCommandResult> Completion);

    private sealed record Run(string NodeId, Channel<AgentRunEvent> Events);

    /// <summary>Manda un comando al nodo e aspetta la risposta. Un nodo che non risponde entro <paramref name="timeout"/> è un errore, non un'attesa infinita.</summary>
    public async Task<NodeCommandResult> SendAsync(string nodeId, string kind, object payload, TimeSpan? timeout = null, CancellationToken ct = default)
    {
        var id = "cmd_" + Guid.NewGuid().ToString("N");
        var pending = new Pending(nodeId, new TaskCompletionSource<NodeCommandResult>(TaskCreationOptions.RunContinuationsAsynchronously));
        _pending[id] = pending;
        Enqueue(nodeId, new NodeCommandEnvelope(id, kind, JsonSerializer.SerializeToElement(payload, NodeJson.Options)));
        try
        {
            return await pending.Completion.Task.WaitAsync(timeout ?? DefaultCommandTimeout, ct).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return new NodeCommandResult(false, "Il nodo non ha risposto in tempo.");
        }
        finally
        {
            _pending.TryRemove(id, out _);
        }
    }

    /// <summary>I comandi in attesa per il nodo (li consegna una volta sola).</summary>
    public IReadOnlyList<NodeCommandEnvelope> Drain(string nodeId)
    {
        var list = new List<NodeCommandEnvelope>();
        if (_queues.TryGetValue(nodeId, out var queue))
        {
            while (list.Count < 16 && queue.TryDequeue(out var command))
                list.Add(command);
        }
        return list;
    }

    /// <summary>Il nodo risponde a un comando. Falso se il comando non è suo o non è più in attesa.</summary>
    public bool Complete(string nodeId, string commandId, NodeCommandResult result) =>
        _pending.TryGetValue(commandId, out var p) && p.NodeId == nodeId && p.Completion.TrySetResult(result);

    /// <summary>
    /// Esegue un turno sul nodo e restituisce i suoi eventi in ordine. Termina sempre con un <see cref="AgentRunCompleted"/>: quello del nodo, oppure uno sintetico se il nodo sparisce
    /// (<see cref="AgentRunResult.NodeLost"/>) o non dà segni per <paramref name="idleTimeout"/>.
    /// </summary>
    public async IAsyncEnumerable<AgentRunEvent> RunAsync(string nodeId, RunTurnSpec spec, TimeSpan idleTimeout, [EnumeratorCancellation] CancellationToken ct = default)
    {
        var run = new Run(nodeId, Channel.CreateUnbounded<AgentRunEvent>());
        _runs[spec.RunId] = run;
        var started = _time.GetUtcNow();
        Enqueue(nodeId, new NodeCommandEnvelope("run_" + spec.RunId, NodeCommandKinds.Run, JsonSerializer.SerializeToElement(spec, NodeJson.Options)));
        try
        {
            var completed = false;
            while (!completed)
            {
                AgentRunEvent? next = null;
                var lost = false;
                using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct);
                idle.CancelAfter(idleTimeout);
                try
                {
                    if (!await run.Events.Reader.WaitToReadAsync(idle.Token).ConfigureAwait(false))
                        lost = true; // il canale è stato chiuso senza un esito: il nodo è sparito
                    else
                        run.Events.Reader.TryRead(out next);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    lost = true; // nessun segno dal nodo
                }

                if (lost)
                {
                    await TryCancelAsync(nodeId, spec.RunId).ConfigureAwait(false);
                    yield return new AgentRunCompleted(new AgentRunResult
                    {
                        IsError = true,
                        NodeLost = true,
                        ErrorDetail = $"Il nodo {nodeId} non risponde più.",
                        Duration = _time.GetUtcNow() - started,
                    });
                    yield break;
                }

                if (next is not null)
                {
                    yield return next;
                    completed = next is AgentRunCompleted;
                }
            }
        }
        finally
        {
            _runs.TryRemove(spec.RunId, out _);
            if (ct.IsCancellationRequested)
                await TryCancelAsync(nodeId, spec.RunId).ConfigureAwait(false); // il Runner ha interrotto il turno (pausa, budget): il nodo ferma Claude
        }
    }

    /// <summary>Il nodo manda gli eventi di un turno. Falso se il turno non è suo o è già chiuso.</summary>
    public bool PostEvents(string nodeId, string runId, IReadOnlyList<AgentRunEvent> events)
    {
        if (!_runs.TryGetValue(runId, out var run) || run.NodeId != nodeId)
            return false;
        foreach (var e in events)
            run.Events.Writer.TryWrite(e);
        return true;
    }

    /// <summary>Il nodo è caduto: i suoi comandi in attesa falliscono e i suoi turni terminano come «nodo perso».</summary>
    public void NodeDown(string nodeId)
    {
        foreach (var (id, p) in _pending.Where(kv => kv.Value.NodeId == nodeId).ToList())
            p.Completion.TrySetResult(new NodeCommandResult(false, $"Il nodo {nodeId} non risponde più."));
        foreach (var run in _runs.Values.Where(r => r.NodeId == nodeId))
            run.Events.Writer.TryComplete();
        if (_queues.TryGetValue(nodeId, out var queue))
        {
            while (queue.TryDequeue(out _)) { /* comandi per un nodo che non c'è più */ }
        }
    }

    private void Enqueue(string nodeId, NodeCommandEnvelope command) => _queues.GetOrAdd(nodeId, _ => new ConcurrentQueue<NodeCommandEnvelope>()).Enqueue(command);

    private async Task TryCancelAsync(string nodeId, string runId)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await SendAsync(nodeId, NodeCommandKinds.CancelRun, new CancelRunSpec(runId), TimeSpan.FromSeconds(5), timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // il nodo non c'è: non c'è nulla da annullare
        }
    }
}
