using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using GECO.Omni.Workforce.Domain;
using GECO.Omni.Workforce.NodeAgent;
using GECO.Omni.Workforce.Runtime.ClaudeCode;
using GECO.Omni.Workforce.Scheduling;
using Microsoft.Extensions.Logging;

namespace GECO.Omni.Workforce.NodeHost;

/// <summary>
/// Esegue sul nodo i comandi del control plane (ADR-014): un turno di Claude Code, il worktree di un task, le modifiche di un worktree, un pacchetto Wake-on-LAN.
/// Il nodo si fida del control plane solo per ciò che serve a eseguire (prompt, permessi del turno, token di turno), non per <b>dove</b>: gli indirizzi dell'hook e del bus devono
/// essere quelli del control plane configurato, gli identificativi non possono contenere separatori di percorso, i worktree stanno nella cartella dell'agente, i repository si nominano
/// ma non si scelgono per percorso. La configurazione generata (<c>settings.json</c>, <c>mcp.json</c>) sta in una cartella <b>fuori</b> da quella in cui l'agente scrive.
/// </summary>
public sealed partial class NodeCommandExecutor : INodeCommandHandler
{
    private static readonly string[] KnownBuiltIns = ["Bash", "Read", "Write", "Edit", "MultiEdit", "Glob", "Grep", "WebSearch"];
    private static readonly TimeSpan FlushEvery = TimeSpan.FromMilliseconds(200);

    private readonly TimeProvider _time = TimeProvider.System;
    private readonly NodeHostOptions _options;
    private readonly string _data;
    private readonly string _hookRelay;
    private readonly string _busExecutable;
    private readonly IAgentRuntime _runtime;
    private readonly IWorkspaceProvider _workspaces;
    private readonly IWakeSender _wake;
    private readonly ILogger _log;
    private readonly ConcurrentDictionary<string, Active> _runs = new(StringComparer.Ordinal);

    private sealed record Active(string? TaskId, CancellationTokenSource Cancel);

    /// <summary>Crea l'esecutore.</summary>
    public NodeCommandExecutor(NodeHostOptions options, string hookRelayPath, string busExecutablePath, IAgentRuntime runtime, IWorkspaceProvider workspaces, IWakeSender wake, ILogger log)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _hookRelay = hookRelayPath;
        _busExecutable = busExecutablePath;
        _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
        _workspaces = workspaces ?? throw new ArgumentNullException(nameof(workspaces));
        _wake = wake ?? throw new ArgumentNullException(nameof(wake));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _data = Path.GetFullPath(options.DataDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".geco-node"));
        Directory.CreateDirectory(_data);
    }

    /// <inheritdoc />
    public IReadOnlyCollection<string> ActiveTaskIds => [.. _runs.Values.Select(r => r.TaskId).Where(t => t is not null).Select(t => t!).Distinct(StringComparer.Ordinal)];

    /// <inheritdoc />
    public void CancelTask(string taskId)
    {
        foreach (var run in _runs.Values.Where(r => r.TaskId == taskId))
        {
            try { run.Cancel.Cancel(); }
            catch (ObjectDisposedException) { /* il turno è già finito */ }
        }
    }

    /// <inheritdoc />
    public async Task<NodeCommandResult> HandleAsync(NodeCommandEnvelope command, IRunEventSink events, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        try
        {
            switch (command.Kind)
            {
                case NodeCommandKinds.Run:
                    return await RunAsync(command.Payload.Deserialize<RunTurnSpec>(NodeJson.Options) ?? throw new InvalidDataException("turno vuoto"), events, ct).ConfigureAwait(false);
                case NodeCommandKinds.CancelRun:
                    if (command.Payload.Deserialize<CancelRunSpec>(NodeJson.Options) is { } cancel && _runs.TryGetValue(cancel.RunId, out var active))
                        active.Cancel.Cancel();
                    return new NodeCommandResult(true);
                case NodeCommandKinds.PrepareWorkspace:
                    return await PrepareWorkspaceAsync(command.Payload.Deserialize<PrepareWorkspaceSpec>(NodeJson.Options) ?? throw new InvalidDataException("richiesta vuota"), ct).ConfigureAwait(false);
                case NodeCommandKinds.DescribeChanges:
                    return await DescribeAsync(command.Payload.Deserialize<DescribeChangesSpec>(NodeJson.Options) ?? throw new InvalidDataException("richiesta vuota"), ct).ConfigureAwait(false);
                case NodeCommandKinds.Wake:
                    return await WakeAsync(command.Payload.Deserialize<WakeSpec>(NodeJson.Options) ?? throw new InvalidDataException("richiesta vuota"), ct).ConfigureAwait(false);
                default:
                    return new NodeCommandResult(false, "Comando sconosciuto.");
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or JsonException or ArgumentException)
        {
            // Solo il tipo: il messaggio di git o del runtime può contenere percorsi o parti del task.
            _log.LogWarning("Comando {Kind} rifiutato: {Type}", command.Kind, ex.GetType().Name);
            return new NodeCommandResult(false, ex is InvalidDataException or ArgumentException ? ex.Message : "errore del nodo: " + ex.GetType().Name);
        }
    }

    // ───────────── un turno di Claude Code ─────────────

    private async Task<NodeCommandResult> RunAsync(RunTurnSpec spec, IRunEventSink sink, CancellationToken ct)
    {
        Validate(spec);
        var agentDir = AgentDirectory(spec.TenantId, spec.AgentId);
        var managedDir = ManagedDirectory(spec.TenantId, spec.AgentId);
        Directory.CreateDirectory(agentDir);
        Directory.CreateDirectory(managedDir);
        // Le istruzioni dell'agente stanno nella cartella GESTITA (fuori da quella in cui scrive) e arrivano a Claude con --append-system-prompt-file: nessun CLAUDE.md viene caricato.
        if (spec.ClaudeMd.Length > 0)
            await File.WriteAllTextAsync(Path.Combine(managedDir, "instructions.md"), spec.ClaudeMd, new UTF8Encoding(false), ct).ConfigureAwait(false);

        var workingDirectory = agentDir;
        if (spec.WorkspacePath is { } workspace)
        {
            // Il worktree lo ha preparato questo stesso nodo dentro la cartella dell'agente: qualunque altro percorso non è nostro da usare come cartella di lavoro.
            if (!WorkspacePaths.IsWithin(agentDir, workspace))
                throw new InvalidDataException("La cartella di lavoro indicata non è dentro la cartella dell'agente su questo nodo.");
            workingDirectory = Path.GetFullPath(workspace);
        }

        WriteManagedConfig(spec, managedDir);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var active = new Active(spec.TaskId, cts);
        _runs[spec.RunId] = active;
        var completedPosted = false;
        try
        {
            var request = new AgentRunRequest
            {
                Identity = new AgentIdentity(spec.AgentId, spec.TenantId),
                SessionId = spec.SessionId,
                ResumeSession = spec.Resume,
                Prompt = spec.Prompt,
                WorkingDirectory = workingDirectory,
                ManagedConfigDirectory = managedDir,
                BuiltInTools = spec.BuiltInTools,
                UseAccountConnectors = spec.UseAccountConnectors,
                Model = spec.Model,
                Timeout = TimeSpan.FromSeconds(Math.Clamp(spec.TimeoutSeconds, 10, 4 * 3600)),
            };

            var batch = new List<AgentRunEvent>();
            var lastFlush = _time.GetUtcNow();
            try
            {
                await foreach (var e in _runtime.RunAsync(request, cts.Token).ConfigureAwait(false))
                {
                    batch.Add(e);
                    if (e is AgentRunCompleted)
                        completedPosted = true;
                    if (e is AgentRunCompleted || batch.Count >= 16 || _time.GetUtcNow() - lastFlush >= FlushEvery)
                    {
                        await sink.PostAsync(spec.RunId, [.. batch], ct).ConfigureAwait(false);
                        batch.Clear();
                        lastFlush = _time.GetUtcNow();
                    }
                }
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested && !ct.IsCancellationRequested)
            {
                // Il control plane ha tolto o annullato il task (o il Runner ha interrotto il turno): chi aspetta il turno lo chiude con un esito esplicito invece di restare appeso.
                // Se il turno era già chiuso dall'altra parte il control plane risponde 409 e l'evento si scarta.
                try
                {
                    await sink.PostAsync(spec.RunId, [new AgentRunCompleted(new AgentRunResult { IsError = true, ErrorDetail = "Turno interrotto sul nodo: il task non è più assegnato a questo nodo o è stato annullato." })], CancellationToken.None).ConfigureAwait(false);
                }
                catch (HttpRequestException)
                {
                    // il control plane non c'è: nessuno aspetta
                }
                return new NodeCommandResult(true);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.LogError("Il turno {Run} è fallito: {Type}", spec.RunId, ex.GetType().Name);
                batch.Add(new AgentRunCompleted(new AgentRunResult { IsError = true, ErrorDetail = "Errore del nodo durante il turno: " + ex.GetType().Name }));
                completedPosted = true;
            }

            if (batch.Count > 0)
                await sink.PostAsync(spec.RunId, [.. batch], ct).ConfigureAwait(false);
            if (!completedPosted)
                await sink.PostAsync(spec.RunId, [new AgentRunCompleted(new AgentRunResult { IsError = true, ErrorDetail = "Il runtime non ha prodotto un esito." })], ct).ConfigureAwait(false);
            return new NodeCommandResult(true);
        }
        finally
        {
            _runs.TryRemove(spec.RunId, out _);
            var mcp = Path.Combine(managedDir, "mcp.json");
            if (File.Exists(mcp))
                File.Delete(mcp); // il token di turno non resta su disco
        }
    }

    private void Validate(RunTurnSpec spec)
    {
        if (!Id().IsMatch(spec.TenantId) || !Id().IsMatch(spec.AgentId))
            throw new InvalidDataException("Identificativo non valido.");
        if (!RunIdPattern().IsMatch(spec.RunId))
            throw new InvalidDataException("Id del turno non valido.");
        var control = new Uri(_options.ControlPlane);
        foreach (var url in new[] { spec.HookEndpoint, spec.BusEndpoint })
        {
            // L'hook decide cosa l'agente può fare e il bus riceve i suoi messaggi: solo il control plane configurato, mai un indirizzo scelto da chi manda il comando.
            if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || !string.Equals(u.Authority, control.Authority, StringComparison.OrdinalIgnoreCase) || u.Scheme != control.Scheme)
                throw new InvalidDataException("Gli indirizzi dell'hook e del bus devono essere quelli del control plane configurato.");
        }
        if (spec.BuiltInTools.Any(t => !KnownBuiltIns.Contains(t, StringComparer.Ordinal)))
            throw new InvalidDataException("Tool nativo sconosciuto.");
        if (spec.BusToken.Length < 32)
            throw new InvalidDataException("Token di turno mancante o troppo corto.");
        foreach (var name in spec.OtherMcpServers)
        {
            if (!_options.McpServers.ContainsKey(name))
                throw new InvalidDataException($"Il nodo non conosce il server MCP '{name}'.");
        }
    }

    private void WriteManagedConfig(RunTurnSpec spec, string managedDir)
    {
        // Il token del turno accompagna l'hook: una chiamata dalla rete Tailscale (non da questa macchina) senza il token del SUO turno viene rifiutata dal control plane (ADR-015).
        var hook = ClaudeCodeManagedSettings.HookCommand(_hookRelay, new Uri(spec.HookEndpoint + (spec.HookEndpoint.Contains('?', StringComparison.Ordinal) ? "&" : "?") + "t=" + Uri.EscapeDataString(spec.BusToken)));
        File.WriteAllText(Path.Combine(managedDir, "settings.json"), ClaudeCodeManagedSettings.Settings(hook, spec.StaticAllow), new UTF8Encoding(false));

        var bus = _busExecutable.Replace('\\', '/');
        var env = new Dictionary<string, string> { ["GECO_BUS_ENDPOINT"] = spec.BusEndpoint, ["GECO_BUS_TOKEN"] = spec.BusToken };
        var servers = new Dictionary<string, McpServerSpec>
        {
            ["geco-bus"] = bus.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? new McpServerSpec("dotnet", [bus], env) : new McpServerSpec(bus, [], env),
        };
        foreach (var name in spec.OtherMcpServers)
        {
            var s = _options.McpServers[name];
            servers[name] = new McpServerSpec(s.Command, s.Args, s.Env);
        }
        File.WriteAllText(Path.Combine(managedDir, "mcp.json"), ClaudeCodeManagedSettings.McpConfig(servers), new UTF8Encoding(false));
    }

    // ───────────── worktree, modifiche, Wake-on-LAN ─────────────

    private async Task<NodeCommandResult> PrepareWorkspaceAsync(PrepareWorkspaceSpec spec, CancellationToken ct)
    {
        if (!Id().IsMatch(spec.TenantId) || !Id().IsMatch(spec.AgentId))
            throw new InvalidDataException("Identificativo non valido.");
        var lease = await _workspaces.PrepareAsync(new AgentIdentity(spec.AgentId, spec.TenantId), AgentDirectory(spec.TenantId, spec.AgentId), spec.RepoName, spec.BaseRef, spec.Thread, ct).ConfigureAwait(false);
        return new NodeCommandResult(true, null, JsonSerializer.SerializeToElement(lease, NodeJson.Options));
    }

    private async Task<NodeCommandResult> DescribeAsync(DescribeChangesSpec spec, CancellationToken ct)
    {
        // Solo un worktree di questo nodo: il percorso arriva dal control plane, che lo ha avuto da noi, ma qui non si legge mai fuori dai dati del nodo.
        if (!WorkspacePaths.IsWithin(Path.Combine(_data, "agents"), spec.Path))
            throw new InvalidDataException("Il worktree non è in una cartella di questo nodo.");
        var changes = await _workspaces.DescribeChangesAsync(new WorkspaceLease(spec.Path, spec.Branch, spec.BaseCommit), ct).ConfigureAwait(false);
        return new NodeCommandResult(true, null, JsonSerializer.SerializeToElement(changes, NodeJson.Options));
    }

    private async Task<NodeCommandResult> WakeAsync(WakeSpec spec, CancellationToken ct)
    {
        if (!_options.WakeRelay)
            return new NodeCommandResult(false, "Questo nodo non è configurato come relay Wake-on-LAN.");
        await _wake.SendAsync(spec.Mac, spec.Broadcast, null, ct).ConfigureAwait(false);
        return new NodeCommandResult(true);
    }

    private string AgentDirectory(string tenant, string agent) => Path.Combine(_data, "agents", tenant, agent);

    private string ManagedDirectory(string tenant, string agent) => Path.Combine(_data, "managed", tenant, agent);

    [GeneratedRegex("^[a-z0-9][a-z0-9.-]{0,62}$")]
    private static partial Regex Id();

    [GeneratedRegex("^[A-Za-z0-9_-]{1,64}$")]
    private static partial Regex RunIdPattern();
}
