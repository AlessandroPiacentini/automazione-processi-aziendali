namespace GECO.Omni.Workforce;

/// <summary>Una riga dello stato di un nodo.</summary>
/// <param name="Id">Id del nodo.</param>
/// <param name="Status"><c>online</c>, <c>busy</c>, <c>draining</c>, <c>offline</c>, <c>sospeso</c>.</param>
/// <param name="ActiveSessions">Sessioni in corso.</param>
/// <param name="MaxSessions">Sessioni massime.</param>
/// <param name="CanWake">Vero se il nodo ha un Wake-on-LAN configurato.</param>
public sealed record NodeStatusLine(string Id, string Status, int ActiveSessions, int MaxSessions, bool CanWake);

/// <summary>Una riga dello stato di un task in coda o in corso.</summary>
/// <param name="Id">Id del task.</param>
/// <param name="AgentId">Agente.</param>
/// <param name="State">Stato.</param>
/// <param name="NodeId">Nodo, se assegnato.</param>
/// <param name="Note">Ultima motivazione.</param>
public sealed record TaskStatusLine(string Id, string AgentId, string State, string? NodeId, string? Note);

/// <summary>La vista dei nodi per il comando <c>/nodi</c> (il comando non dipende dallo Scheduler).</summary>
public interface INodeStatusView
{
    /// <summary>Nodi e task attivi.</summary>
    ValueTask<(IReadOnlyList<NodeStatusLine> Nodes, IReadOnlyList<TaskStatusLine> Tasks)> GetAsync(CancellationToken ct = default);

    /// <summary>Il CEO chiede di svegliare un nodo. Restituisce l'esito da mostrare.</summary>
    ValueTask<string> WakeAsync(string nodeId, CancellationToken ct = default);
}
