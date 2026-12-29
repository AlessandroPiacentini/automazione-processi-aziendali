using System.Text.Json;
using System.Text.Json.Nodes;
using GECO.Omni.Workforce.Scheduling;

namespace GECO.Omni.Workforce.ControlPlane;

/// <summary>
/// Il runtime degli agenti che sa anche eseguire un turno su un <b>nodo remoto</b> (ADR-014). Il Runner, il Provisioner, l'hook e l'API del bus restano sul control plane: sul nodo gira
/// solo Claude Code. Il nodo riceve ciò che il Provisioner ha generato e lo materializza nella <b>propria</b> cartella.
/// Con <see cref="AgentRunRequest.NodeId"/> assente passa tutto al runtime locale.
/// </summary>
public sealed class RemoteAwareRuntime(IAgentRuntime local, NodeCommandBroker broker, Uri hookEndpoint, Uri busEndpoint) : IAgentRuntime
{
    /// <inheritdoc />
    public IAsyncEnumerable<AgentRunEvent> RunAsync(AgentRunRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.NodeId is null)
            return local.RunAsync(request, ct);

        var spec = BuildSpec(request);
        // Il nodo ha il suo timeout (quello del turno); oltre, con un margine, il control plane lo dà per perso.
        return broker.RunAsync(request.NodeId, spec, request.Timeout + TimeSpan.FromMinutes(2), ct);
    }

    private RunTurnSpec BuildSpec(AgentRunRequest request)
    {
        var mcp = JsonNode.Parse(File.ReadAllText(Path.Combine(request.ManagedConfigDirectory, "mcp.json")))!["mcpServers"]!.AsObject();
        var token = mcp["geco-bus"]!["env"]!["GECO_BUS_TOKEN"]!.GetValue<string>();
        var others = mcp.Select(kv => kv.Key).Where(k => k != "geco-bus").ToList();
        var settings = JsonNode.Parse(File.ReadAllText(Path.Combine(request.ManagedConfigDirectory, "settings.json")))!;
        var allow = settings["permissions"]!["allow"]!.AsArray().Select(n => n!.GetValue<string>()).ToList();
        var instructions = Path.Combine(request.ManagedConfigDirectory, "instructions.md");
        var claudeMd = File.Exists(instructions) ? File.ReadAllText(instructions) : string.Empty;
        // Con un worktree la cartella di lavoro è quella del nodo; altrimenti il nodo usa la cartella del suo agente.
        var workspace = request.AgentDirectory is not null && !string.Equals(request.WorkingDirectory, request.AgentDirectory, StringComparison.Ordinal) ? request.WorkingDirectory : null;

        return new RunTurnSpec(Guid.NewGuid().ToString("N"), request.TaskId, request.Identity.TenantId, request.Identity.AgentId, request.SessionId, request.ResumeSession, request.Prompt,
            request.Model, (int)request.Timeout.TotalSeconds, request.BuiltInTools, allow, request.UseAccountConnectors, others, claudeMd, hookEndpoint.AbsoluteUri, busEndpoint.AbsoluteUri, token, workspace);
    }
}

/// <summary>I worktree dei task: sul control plane per i nodi locali, tramite un comando per quelli remoti (il repository sta sul nodo).</summary>
public sealed class RoutingWorkspaceProvider(IWorkspaceProvider local, NodeCommandBroker broker) : IWorkspaceProvider
{
    /// <inheritdoc />
    public async ValueTask<WorkspaceLease> PrepareAsync(AgentIdentity agent, string agentDirectory, string repoName, string baseRef, string thread, CancellationToken ct = default, string? nodeId = null)
    {
        if (nodeId is null)
            return await local.PrepareAsync(agent, agentDirectory, repoName, baseRef, thread, ct).ConfigureAwait(false);

        var result = await broker.SendAsync(nodeId, NodeCommandKinds.PrepareWorkspace, new PrepareWorkspaceSpec(agent.TenantId, agent.AgentId, null, repoName, baseRef, thread), ct: ct).ConfigureAwait(false);
        if (!result.Ok || result.Payload is not { } payload)
            throw new InvalidOperationException($"Il nodo {nodeId} non ha preparato il worktree: {result.Error ?? "risposta vuota"}");
        var lease = payload.Deserialize<WorkspaceLease>(NodeJson.Options) ?? throw new InvalidOperationException("Risposta del nodo non valida.");
        return lease with { NodeId = nodeId };
    }

    /// <inheritdoc />
    public async ValueTask<WorkspaceChanges> DescribeChangesAsync(WorkspaceLease lease, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(lease);
        if (lease.NodeId is null)
            return await local.DescribeChangesAsync(lease, ct).ConfigureAwait(false);

        var result = await broker.SendAsync(lease.NodeId, NodeCommandKinds.DescribeChanges, new DescribeChangesSpec(lease.Path, lease.Branch, lease.BaseCommit), ct: ct).ConfigureAwait(false);
        if (!result.Ok || result.Payload is not { } payload)
            throw new InvalidOperationException($"Il nodo {lease.NodeId} non ha descritto le modifiche: {result.Error ?? "risposta vuota"}");
        return payload.Deserialize<WorkspaceChanges>(NodeJson.Options) ?? throw new InvalidOperationException("Risposta del nodo non valida.");
    }
}

/// <summary>
/// Il Wake-on-LAN passa dal nodo che sta sulla stessa LAN del bersaglio (<c>via</c> nel manifest): se è questo processo manda il pacchetto UDP, se è un nodo remoto raggiungibile gli
/// manda un comando. Un relay spento o sconosciuto è un errore: il pacchetto non parte, e lo Scheduler lo sa.
/// </summary>
public sealed class RelayWakeSender(IWakeSender direct, string localNodeId, NodeRegistry nodes, NodeCommandBroker broker) : IWakeSender
{
    /// <inheritdoc />
    public async ValueTask SendAsync(string mac, string? broadcast, string? viaNodeId = null, CancellationToken ct = default)
    {
        if (viaNodeId is null || viaNodeId == localNodeId)
        {
            await direct.SendAsync(mac, broadcast, null, ct).ConfigureAwait(false);
            return;
        }

        if (nodes.Find(viaNodeId) is not { IsReachable: true })
            throw new InvalidOperationException($"Il relay {viaNodeId} non è raggiungibile.");
        var result = await broker.SendAsync(viaNodeId, NodeCommandKinds.Wake, new WakeSpec(mac, broadcast), TimeSpan.FromSeconds(15), ct).ConfigureAwait(false);
        if (!result.Ok)
            throw new InvalidOperationException($"Il relay {viaNodeId} non ha inviato il pacchetto: {result.Error}");
    }
}
