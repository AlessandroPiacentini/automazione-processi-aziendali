using GECO.Omni.Workforce.Registry;

namespace GECO.Omni.Workforce.Scheduling;

/// <summary>Stato di un nodo (doc 06 §3).</summary>
public enum NodeStatus
{
    /// <summary>Non risponde (mai registrato o tre heartbeat persi): il valore di default.</summary>
    Offline = 0,

    /// <summary>Raggiungibile e con slot liberi.</summary>
    Online,

    /// <summary>Raggiungibile ma a capacità piena.</summary>
    Busy,

    /// <summary>Non accetta nuovi task: finisce quelli in corso (<c>node.drain</c>).</summary>
    Draining,

    /// <summary>Sospeso dal CEO.</summary>
    Suspended,
}

/// <summary>Un nodo com'è adesso: manifest + ciò che si sa dal vivo.</summary>
/// <param name="Manifest">Il manifest.</param>
/// <param name="Status">Stato.</param>
/// <param name="ActiveSessions">Sessioni agente in corso.</param>
/// <param name="ActiveBrowserSessions">Sessioni che usano il browser.</param>
/// <param name="DetectedCapabilities">Capacità verificate dal nodo all'avvio (<c>claude --version</c>, ffmpeg, Chrome…); <c>null</c> = non ancora verificate.</param>
/// <param name="LastHeartbeat">Ultimo segnale.</param>
public sealed record NodeSnapshot(NodeManifest Manifest, NodeStatus Status, int ActiveSessions, int ActiveBrowserSessions, IReadOnlySet<string>? DetectedCapabilities, DateTimeOffset? LastHeartbeat)
{
    /// <summary>Id del nodo.</summary>
    public string Id => Manifest.Id;

    /// <summary>
    /// Le capacità su cui si può contare: quelle dichiarate nel manifest <b>che il nodo ha confermato</b> all'avvio. Una capacità dichiarata
    /// ma non rilevata (ffmpeg non installato) non vale: assegnare un task che la richiede lo farebbe fallire.
    /// </summary>
    public IReadOnlySet<string> EffectiveCapabilities =>
        DetectedCapabilities is null ? Manifest.Capacita.ToHashSet(StringComparer.Ordinal) : Manifest.Capacita.Where(DetectedCapabilities.Contains).ToHashSet(StringComparer.Ordinal);

    /// <summary>Vero se il nodo è raggiungibile e accetta task (<see cref="NodeStatus.Online"/> o <see cref="NodeStatus.Busy"/>).</summary>
    public bool IsReachable => Status is NodeStatus.Online or NodeStatus.Busy;

    /// <summary>Quota di sessioni usate (0..1).</summary>
    public double Load => Manifest.Limiti.SessioniParallele == 0 ? 1 : (double)ActiveSessions / Manifest.Limiti.SessioniParallele;

    /// <summary>Vero se c'è uno slot libero per una sessione (e per il browser, se serve).</summary>
    public bool HasFreeSlot(bool needsBrowser) =>
        ActiveSessions < Manifest.Limiti.SessioniParallele && (!needsBrowser || ActiveBrowserSessions < Manifest.Limiti.SessioniBrowserParallele);
}

/// <summary>
/// Il Node Registry (doc 03 §2): quali nodi esistono e come stanno. I nodi si registrano all'avvio con le capacità rilevate e mandano
/// un heartbeat ogni 30 s; <see cref="Sweep"/> segna offline chi ne ha persi tre. Il contatore delle sessioni lo tiene il registro
/// (<see cref="TryReserve"/>/<see cref="Release"/>): due assegnazioni concorrenti non possono occupare lo stesso ultimo slot.
/// </summary>
public sealed class NodeRegistry
{
    /// <summary>Intervallo atteso fra due heartbeat.</summary>
    public static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(30);

    /// <summary>Heartbeat persi dopo i quali il nodo è offline.</summary>
    public const int MissedHeartbeatsBeforeOffline = 3;

    private readonly object _gate = new();
    private readonly Dictionary<string, Entry> _nodes = new(StringComparer.Ordinal);

    private sealed class Entry
    {
        public required NodeManifest Manifest { get; set; }
        public NodeStatus Status { get; set; }
        public int Sessions { get; set; }
        public int BrowserSessions { get; set; }
        public IReadOnlySet<string>? Detected { get; set; }
        public DateTimeOffset? LastHeartbeat { get; set; }
        public bool Draining { get; set; }
    }

    /// <summary>Carica i manifest: un nodo con stato <c>sospeso</c> o <c>dismesso</c> resta <see cref="NodeStatus.Suspended"/> e non riceve task.</summary>
    public NodeRegistry(IEnumerable<NodeManifest> manifests)
    {
        ArgumentNullException.ThrowIfNull(manifests);
        foreach (var m in manifests)
        {
            if (!_nodes.TryAdd(m.Id, new Entry { Manifest = m, Status = m.IsActive ? NodeStatus.Offline : NodeStatus.Suspended }))
                throw new ArgumentException($"Nodo duplicato: {m.Id}.", nameof(manifests));
        }
    }

    /// <summary>Tutti i nodi.</summary>
    public IReadOnlyList<NodeSnapshot> Snapshot()
    {
        lock (_gate)
            return [.. _nodes.Values.Select(Make).OrderBy(n => n.Id, StringComparer.Ordinal)];
    }

    /// <summary>Un nodo, o null.</summary>
    public NodeSnapshot? Find(string nodeId)
    {
        lock (_gate)
            return _nodes.TryGetValue(nodeId, out var e) ? Make(e) : null;
    }

    /// <summary>
    /// Il nodo si presenta (avvio o riconnessione) con le capacità rilevate. Un nodo sconosciuto o sospeso non si registra (devolve falso): un nodo non
    /// previsto dal manifest in git non entra, qualunque certificato abbia.
    /// </summary>
    public bool Register(string nodeId, IEnumerable<string> detectedCapabilities, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(detectedCapabilities);
        lock (_gate)
        {
            if (!_nodes.TryGetValue(nodeId, out var e) || !e.Manifest.IsActive)
                return false;
            e.Detected = detectedCapabilities.ToHashSet(StringComparer.Ordinal);
            e.LastHeartbeat = at;
            e.Draining = false;
            e.Sessions = 0; // una riconnessione riparte da zero: le sessioni di prima sono perse (il requeue lo decide lo Scheduler)
            e.BrowserSessions = 0;
            Recompute(e);
            return true;
        }
    }

    /// <summary>Un heartbeat: il nodo è vivo. Falso se il nodo non è registrato.</summary>
    public bool Heartbeat(string nodeId, DateTimeOffset at)
    {
        lock (_gate)
        {
            if (!_nodes.TryGetValue(nodeId, out var e) || e.Status is NodeStatus.Suspended or NodeStatus.Offline || e.LastHeartbeat is null)
                return false; // un nodo dato per caduto deve ri-registrarsi: le sue sessioni sono già state azzerate
            e.LastHeartbeat = at;
            Recompute(e);
            return true;
        }
    }

    /// <summary>Segna offline i nodi che non danno segni da <see cref="MissedHeartbeatsBeforeOffline"/> intervalli; restituisce quelli appena caduti.</summary>
    public IReadOnlyList<NodeSnapshot> Sweep(DateTimeOffset now)
    {
        lock (_gate)
        {
            var fallen = new List<NodeSnapshot>();
            foreach (var e in _nodes.Values)
            {
                if (e.Status is NodeStatus.Offline or NodeStatus.Suspended || e.LastHeartbeat is not { } last)
                    continue;
                if (now - last >= HeartbeatInterval * MissedHeartbeatsBeforeOffline)
                {
                    e.Status = NodeStatus.Offline;
                    e.Sessions = 0;
                    e.BrowserSessions = 0;
                    fallen.Add(Make(e));
                }
            }
            return fallen;
        }
    }

    /// <summary>Occupa uno slot sul nodo, atomicamente. Falso se il nodo non è raggiungibile o non ha slot.</summary>
    public bool TryReserve(string nodeId, bool needsBrowser)
    {
        lock (_gate)
        {
            if (!_nodes.TryGetValue(nodeId, out var e) || e.Status is not (NodeStatus.Online or NodeStatus.Busy))
                return false;
            if (!Make(e).HasFreeSlot(needsBrowser))
                return false;
            e.Sessions++;
            if (needsBrowser)
                e.BrowserSessions++;
            Recompute(e);
            return true;
        }
    }

    /// <summary>Libera uno slot (a fine task o per un task caduto).</summary>
    public void Release(string nodeId, bool usedBrowser)
    {
        lock (_gate)
        {
            if (!_nodes.TryGetValue(nodeId, out var e))
                return;
            e.Sessions = Math.Max(0, e.Sessions - 1);
            if (usedBrowser)
                e.BrowserSessions = Math.Max(0, e.BrowserSessions - 1);
            Recompute(e);
        }
    }

    /// <summary>Il nodo non accetta nuovi task (<c>node.drain</c>).</summary>
    public bool Drain(string nodeId) => SetDraining(nodeId, true);

    /// <summary>Il nodo torna ad accettare task.</summary>
    public bool Undrain(string nodeId) => SetDraining(nodeId, false);

    /// <summary>Segna il nodo come sospeso (CEO) o lo riattiva: la sospensione dura finché il CEO non la toglie, non dipende dal manifest.</summary>
    public bool SetSuspended(string nodeId, bool suspended)
    {
        lock (_gate)
        {
            if (!_nodes.TryGetValue(nodeId, out var e) || !e.Manifest.IsActive)
                return false;
            if (suspended)
            {
                e.Status = NodeStatus.Suspended;
            }
            else if (e.Status == NodeStatus.Suspended)
            {
                e.Status = NodeStatus.Offline; // riattivato: tornerà online al prossimo heartbeat
                e.LastHeartbeat = null;
            }
            return true;
        }
    }

    private bool SetDraining(string nodeId, bool draining)
    {
        lock (_gate)
        {
            if (!_nodes.TryGetValue(nodeId, out var e))
                return false;
            e.Draining = draining;
            Recompute(e);
            return true;
        }
    }

    private void Recompute(Entry e)
    {
        if (e.Status is NodeStatus.Suspended or NodeStatus.Offline && e.LastHeartbeat is null)
            return;
        if (e.Status == NodeStatus.Suspended)
            return;
        e.Status = e.Draining ? NodeStatus.Draining : e.Sessions >= e.Manifest.Limiti.SessioniParallele ? NodeStatus.Busy : NodeStatus.Online;
    }

    private static NodeSnapshot Make(Entry e) => new(e.Manifest, e.Status, e.Sessions, e.BrowserSessions, e.Detected, e.LastHeartbeat);
}
