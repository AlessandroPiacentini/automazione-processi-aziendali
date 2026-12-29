namespace GECO.Omni.Workforce.Scheduling;

/// <summary>Cosa fare se nessun nodo compatibile è online (<c>se_offline</c> del manifest dell'agente).</summary>
public enum OfflineAction
{
    /// <summary>Sveglia un nodo compatibile, altrimenti accoda con SLA.</summary>
    WakeOrQueue,

    /// <summary>Accoda con SLA.</summary>
    Queue,

    /// <summary>Chiedi al CEO se accendere il nodo.</summary>
    AskCeo,
}

/// <summary>Ciò che un task chiede ai nodi.</summary>
/// <param name="AgentId">L'agente che lo esegue.</param>
/// <param name="Tenant">Il tenant del task.</param>
/// <param name="Requirements">Capacità richieste (<c>requisiti</c> del manifest dell'agente, più quelle del task).</param>
/// <param name="PreferredNodes">Nodi preferiti, in ordine (<c>preferenze_nodo</c>).</param>
/// <param name="OnOffline">Politica se nessun nodo compatibile è online.</param>
/// <param name="QueueSla">SLA di attesa in coda.</param>
/// <param name="Long">Vero per un task lungo: preferisce i nodi sempre accesi.</param>
/// <param name="Urgent">Vero per un'urgenza: il Wake-on-LAN è ammesso anche nelle fasce di silenzio.</param>
/// <param name="InternalDepartment">Vero per un reparto interno (progetti GECO): ha la stessa fiducia del tenant <c>personale</c>, quindi i nodi che ammettono «personale» lo ammettono.</param>
public sealed record PlacementRequest(
    string AgentId,
    string Tenant,
    IReadOnlyList<string> Requirements,
    IReadOnlyList<string> PreferredNodes,
    OfflineAction OnOffline = OfflineAction.WakeOrQueue,
    TimeSpan? QueueSla = null,
    bool Long = false,
    bool Urgent = false,
    bool InternalDepartment = false)
{
    /// <summary>Vero se il task usa il browser (una capacità <c>chrome:*</c>).</summary>
    public bool NeedsBrowser => Requirements.Any(r => r.StartsWith("chrome:", StringComparison.Ordinal));
}

/// <summary>La decisione dello Scheduler per un task.</summary>
public abstract record PlacementDecision;

/// <summary>Esegui sul nodo.</summary>
/// <param name="NodeId">Il nodo.</param>
public sealed record AssignTo(string NodeId) : PlacementDecision;

/// <summary>Sveglia il nodo (Wake-on-LAN, tramite <paramref name="ViaNodeId"/>) e riprova quando è online.</summary>
/// <param name="NodeId">Il nodo da svegliare.</param>
/// <param name="ViaNodeId">Il nodo che invia il pacchetto.</param>
public sealed record WakeNode(string NodeId, string ViaNodeId) : PlacementDecision;

/// <summary>Accoda: nessun nodo adatto adesso (o nessuno che si possa svegliare).</summary>
/// <param name="Sla">Entro quanto deve partire; alla scadenza si scala al responsabile e si avvisa il CEO.</param>
/// <param name="Reason">Perché.</param>
public sealed record QueueTask(TimeSpan Sla, string Reason) : PlacementDecision;

/// <summary>Chiedi al CEO se accendere uno dei nodi.</summary>
/// <param name="CandidateNodes">I nodi spenti che andrebbero bene.</param>
public sealed record AskCeoToWake(IReadOnlyList<string> CandidateNodes) : PlacementDecision;

/// <summary>Nessun nodo potrà mai eseguirlo (requisiti o tenant che nessun nodo attivo soddisfa): non si accoda per sempre.</summary>
/// <param name="Reason">Perché.</param>
public sealed record Unplaceable(string Reason) : PlacementDecision;

/// <summary>
/// L'algoritmo di assegnazione (doc 06 §4), una funzione pura sullo stato dei nodi.
/// <list type="number">
/// <item>Candidati: raggiungibili (<c>online</c>/<c>busy</c>), con tutte le capacità richieste (verificate dal nodo, non solo dichiarate), tenant ammesso, uno slot libero (e uno slot browser se serve). Un nodo <c>draining</c> o sospeso non è mai candidato.</item>
/// <item>Fra i candidati: preferenze dell'agente, poi il carico minore, poi — per i task lunghi — i nodi sempre accesi.</item>
/// <item>Nessun candidato: se nessun nodo attivo potrà mai soddisfarlo → <see cref="Unplaceable"/>; altrimenti la politica <c>se_offline</c> (sveglia, accoda, chiedi).</item>
/// </list>
/// Il Wake-on-LAN parte solo se il nodo ha il MAC, il nodo che lo invia (<c>via</c>) è raggiungibile e non si è in una fascia di silenzio (salvo urgenza).
/// </summary>
public static class PlacementPlanner
{
    /// <summary>SLA di attesa quando il manifest non ne dice uno.</summary>
    public static readonly TimeSpan DefaultSla = TimeSpan.FromHours(2);

    /// <summary>Decide dove eseguire il task.</summary>
    /// <param name="request">Il task.</param>
    /// <param name="nodes">Stato dei nodi.</param>
    /// <param name="localTime">L'ora locale del CEO (per le fasce di silenzio).</param>
    public static PlacementDecision Decide(PlacementRequest request, IReadOnlyList<NodeSnapshot> nodes, TimeSpan localTime)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(nodes);

        var compatible = nodes.Where(n => n.Manifest.IsActive && Satisfies(n, request)).ToList();
        if (compatible.Count == 0)
            return new Unplaceable($"Nessun nodo attivo ha {(request.Requirements.Count == 0 ? "i requisiti" : string.Join(", ", request.Requirements))} ed è ammesso per il tenant '{request.Tenant}'.");

        var candidates = compatible.Where(n => n.IsReachable && n.HasFreeSlot(request.NeedsBrowser)).ToList();
        if (candidates.Count > 0)
        {
            var best = candidates
                .OrderBy(n => PreferenceRank(n, request))
                .ThenBy(n => n.Load)
                .ThenBy(n => request.Long && n.Manifest.SempreAcceso ? 0 : 1)
                .ThenBy(n => n.Id, StringComparer.Ordinal)
                .First();
            return new AssignTo(best.Id);
        }

        var sla = request.QueueSla ?? DefaultSla;
        var sleeping = compatible.Where(n => n.Status == NodeStatus.Offline).ToList();
        switch (request.OnOffline)
        {
            case OfflineAction.AskCeo when sleeping.Count > 0:
                return new AskCeoToWake([.. sleeping.Select(n => n.Id)]);

            case OfflineAction.WakeOrQueue:
                foreach (var node in sleeping.OrderBy(n => PreferenceRank(n, request)).ThenBy(n => n.Id, StringComparer.Ordinal))
                {
                    if (node.Manifest.WakeOnLan is not { } wol)
                        continue;
                    if (node.Manifest.IsQuiet(localTime) && !request.Urgent)
                        continue;
                    var relay = nodes.FirstOrDefault(n => n.Id == wol.Via);
                    if (relay is { IsReachable: true })
                        return new WakeNode(node.Id, relay.Id);
                }
                break;
        }

        return new QueueTask(sla, compatible.Any(n => n.IsReachable) ? "Tutti i nodi compatibili sono a capacità piena." : "Nessun nodo compatibile è online e nessuno si può svegliare ora.");
    }

    /// <summary>Vero se il nodo, a prescindere da stato e carico, potrebbe eseguire il task.</summary>
    public static bool Satisfies(NodeSnapshot node, PlacementRequest request) =>
        (node.Manifest.TenantAmmessi.Contains(request.Tenant, StringComparer.Ordinal) || request.InternalDepartment && node.Manifest.TenantAmmessi.Contains("personale", StringComparer.Ordinal)) && request.Requirements.All(r => node.EffectiveCapabilities.Contains(r));

    private static int PreferenceRank(NodeSnapshot node, PlacementRequest request)
    {
        var i = request.PreferredNodes.ToList().IndexOf(node.Id);
        return i < 0 ? int.MaxValue : i;
    }
}
