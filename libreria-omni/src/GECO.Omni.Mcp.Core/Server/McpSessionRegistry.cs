using System.Collections.Concurrent;
using GECO.Omni.Mcp.Abstractions;

namespace GECO.Omni.Mcp.Core.Server;

/// <summary>
/// Live MCP sessions of a server process, keyed by <c>Mcp-Session-Id</c>.
/// <para>
/// Transports that can serve more than one client concurrently (Streamable HTTP) create one
/// session per <c>initialize</c> and look it up on every subsequent request. A single shared
/// session would let one client's <c>clientInfo</c>, negotiated protocol version and per-session
/// state overwrite another's.
/// </para>
/// <para>
/// Also the authoritative liveness signal for a host UI: the presence of a session says a client
/// is attached, which a process id cannot (a launcher process typically exits immediately after
/// handing the command to an existing terminal window).
/// </para>
/// </summary>
public sealed class McpSessionRegistry
{    /// <summary>Session <see cref="IMcpServerSession.Items"/> key holding the host-assigned correlation id.</summary>
    public const string HostSessionIdItem = "host.sessionId";

    private readonly ConcurrentDictionary<string, Entry> _sessions = new(StringComparer.Ordinal);
    private readonly TimeProvider _time;

    /// <summary>Crea il registro. <paramref name="time"/>: l'orologio di scadenza e di "ultimo contatto" (default: quello di sistema).</summary>
    public McpSessionRegistry(TimeProvider? time = null) => _time = time ?? TimeProvider.System;

    /// <summary>Sessions currently tracked.</summary>
    public int Count => _sessions.Count;

    /// <summary>
    /// Creates a session for an <c>initialize</c> request. <paramref name="hostSessionId"/> is an
    /// optional correlation token supplied by whoever launched the client (a UI row, a job id);
    /// it is stored in <see cref="IMcpServerSession.Items"/> and echoed back in snapshots.
    /// </summary>
    public MutableMcpServerSession Create(string? hostSessionId = null)
    {
        var session = new MutableMcpServerSession();
        if (!string.IsNullOrWhiteSpace(hostSessionId))
            session.Items[HostSessionIdItem] = hostSessionId;
        _sessions[session.SessionId] = new Entry(session, _time.GetUtcNow());
        return session;
    }

    /// <summary>Looks up a session by its <c>Mcp-Session-Id</c>.</summary>
    public bool TryGet(string? sessionId, out MutableMcpServerSession session)
    {
        session = null!;
        if (string.IsNullOrWhiteSpace(sessionId)) return false;
        if (!_sessions.TryGetValue(sessionId, out var entry)) return false;
        session = entry.Session;
        return true;
    }

    /// <summary>
    /// Records activity on a session, keeping it out of reach of <see cref="Sweep"/> and feeding
    /// the "last seen" column of a host UI. No-op for unknown ids.
    /// </summary>
    public void Touch(string? sessionId, string? method = null, string? toolName = null)
    {
        if (string.IsNullOrWhiteSpace(sessionId)) return;
        if (!_sessions.TryGetValue(sessionId, out var entry)) return;
        entry.LastSeenUtc = _time.GetUtcNow();
        if (method is not null) entry.LastMethod = method;
        if (toolName is null) return;
        entry.LastToolName = toolName;

        // Chi osserva (la home dello Studio) non deve poter fermare una chiamata: un gestore che solleva non conta.
        var gestori = ToolInvoked;
        if (gestori is null) return;
        entry.Session.Items.TryGetValue(HostSessionIdItem, out var host);
        try
        {
            gestori(new McpToolActivity(sessionId, toolName, entry.Session.ClientInfo?.Name, host as string, entry.LastSeenUtc));
        }
        catch
        {
            // l'osservazione non ferma la richiesta
        }
    }

    /// <summary>
    /// Sollevato a ogni chiamata di un tool su una sessione nota, a chiamata conclusa: chi, quale tool, quando. Nessun argomento:
    /// serve a mostrare l'attività, non a registrarla (per quello c'è l'audit).
    /// </summary>
    public event Action<McpToolActivity>? ToolInvoked;

    /// <summary>
    /// Segna una richiesta in corso sulla sessione fino al Dispose del valore restituito. Una
    /// sessione con richieste in corso non scade: l'attività si registrava solo a fine chiamata, e
    /// un tools/call di 20 minuti (un replay lungo) faceva sembrare la sessione ferma, che lo sweep
    /// toglieva mentre lavorava; la chiamata successiva riceveva 404.
    /// </summary>
    public IDisposable BeginRequest(string? sessionId)
    {
        if (string.IsNullOrWhiteSpace(sessionId) || !_sessions.TryGetValue(sessionId, out var entry))
            return NessunaRichiesta.Istanza;
        Interlocked.Increment(ref entry.InFlight);
        entry.LastSeenUtc = _time.GetUtcNow();
        return new RichiestaInCorso(entry, _time);
    }

    private sealed class RichiestaInCorso(Entry entry, TimeProvider time) : IDisposable
    {
        private int _chiusa;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _chiusa, 1) != 0) return;
            Interlocked.Decrement(ref entry.InFlight);
            entry.LastSeenUtc = time.GetUtcNow();
        }
    }

    private sealed class NessunaRichiesta : IDisposable
    {
        public static readonly NessunaRichiesta Istanza = new();
        public void Dispose() { }
    }

    /// <summary>
    /// Marks whether the client holds the server-to-client SSE stream open. A session that once
    /// held the stream and no longer does has gone away — the client was closed — which is a
    /// different state from one that simply never opened a stream.
    /// </summary>
    public void SetStreamAttached(string? sessionId, bool attached)
    {
        if (string.IsNullOrWhiteSpace(sessionId)) return;
        if (!_sessions.TryGetValue(sessionId, out var entry)) return;
        entry.StreamAttached = attached;
        if (attached) entry.EverHadStream = true;
        else entry.DisconnectedAtUtc = _time.GetUtcNow();
        entry.LastSeenUtc = _time.GetUtcNow();
    }

    /// <summary>
    /// Raised after a session leaves, whichever way — explicit goodbye or sweep.
    ///
    /// <para>
    /// Chi tiene risorse per conto di una sessione deve poterle rilasciare quando quella sessione
    /// non c'è più. Senza questo evento, un possesso acquisito da un client che poi sparisce
    /// resterebbe registrato per sempre: il cluster non si spegnerebbe mai e nessuno saprebbe
    /// perché. I gestori vengono invocati in modo protetto — un gestore che solleva non deve
    /// impedire agli altri di ripulire.
    /// </para>
    /// </summary>
    public event Action<string>? SessionRemoved;

    /// <summary>Drops a session explicitly (client said goodbye, host cancelled the run).</summary>
    public bool Remove(string? sessionId)
    {
        if (string.IsNullOrWhiteSpace(sessionId) || !_sessions.TryRemove(sessionId, out _))
            return false;
        Notifica(sessionId);
        return true;
    }

    private void Notifica(string sessionId)
    {
        foreach (var handler in SessionRemoved?.GetInvocationList() ?? [])
        {
            try { ((Action<string>)handler)(sessionId); }
            catch { /* un gestore rotto non deve bloccare la pulizia degli altri */ }
        }
    }

    /// <summary>
    /// Removes stale sessions. MCP has no mandatory goodbye, so an abandoned client would
    /// otherwise linger forever. Sessions holding the SSE stream open are never swept — the open
    /// connection is proof of life.
    /// </summary>
    /// <param name="idleTtl">
    /// How long a session that never opened a stream may stay idle.
    /// </param>
    /// <param name="disconnectedTtl">
    /// How long a session whose stream <em>dropped</em> is kept before removal. Much shorter:
    /// the closed stream already tells us the client is gone, and leaving it listed would show
    /// a dead session as live.
    /// </param>
    public int Sweep(TimeSpan idleTtl, TimeSpan? disconnectedTtl = null)
    {
        var now = _time.GetUtcNow();
        var idleCutoff = now - idleTtl;
        var goneCutoff = now - (disconnectedTtl ?? TimeSpan.FromMinutes(2));
        var removed = 0;

        foreach (var (id, entry) in _sessions)
        {
            if (entry.StreamAttached || Volatile.Read(ref entry.InFlight) > 0) continue;

            var expired = entry.DisconnectedAtUtc is { } gone
                ? gone < goneCutoff
                : entry.LastSeenUtc < idleCutoff;

            if (expired && _sessions.TryRemove(id, out _))
            {
                removed++;
                Notifica(id);
            }
        }
        return removed;
    }

    /// <summary>Point-in-time view of every live session, newest first.</summary>
    public IReadOnlyList<McpSessionSnapshot> Snapshot() =>
        _sessions.Values
            .Select(e => new McpSessionSnapshot(
                SessionId:       e.Session.SessionId,
                HostSessionId:   e.Session.Items.TryGetValue(HostSessionIdItem, out var h) ? h as string : null,
                ClientName:      e.Session.ClientInfo?.Name,
                ClientVersion:   e.Session.ClientInfo?.Version,
                ProtocolVersion: e.Session.ProtocolVersion,
                ConnectedAtUtc:  e.ConnectedAtUtc,
                LastSeenUtc:     e.LastSeenUtc,
                StreamAttached:  e.StreamAttached,
                Disconnected:    e is { EverHadStream: true, StreamAttached: false },
                DisconnectedAtUtc: e.DisconnectedAtUtc,
                LastMethod:      e.LastMethod,
                LastToolName:    e.LastToolName))
            .OrderByDescending(s => s.ConnectedAtUtc)
            .ToArray();

    private sealed class Entry
    {
        public Entry(MutableMcpServerSession session, DateTimeOffset adesso)
        {
            Session        = session;
            ConnectedAtUtc = adesso;
            LastSeenUtc    = ConnectedAtUtc;
        }

        public MutableMcpServerSession Session { get; }
        public DateTimeOffset ConnectedAtUtc { get; }
        public DateTimeOffset LastSeenUtc { get; set; }
        public bool StreamAttached { get; set; }

        /// <summary>True once the client has held the SSE stream at least once.</summary>
        public bool EverHadStream { get; set; }

        /// <summary>When the stream dropped, i.e. when the client went away.</summary>
        public DateTimeOffset? DisconnectedAtUtc { get; set; }

        public string? LastMethod { get; set; }
        public string? LastToolName { get; set; }

        /// <summary>Richieste in corso (campo per Interlocked): la sessione non scade finché ce ne sono.</summary>
        public int InFlight;
    }
}

/// <summary>
/// Read-only view of one live MCP session, for diagnostics and host UIs.
/// <para>
/// <c>Disconnected</c> is true when the client held the SSE stream and dropped it: the session
/// is dead, not merely quiet — which is what lets a UI stop showing a closed terminal as live.
/// </para>
/// </summary>
public sealed record McpSessionSnapshot(
    string SessionId,
    string? HostSessionId,
    string? ClientName,
    string? ClientVersion,
    string ProtocolVersion,
    DateTimeOffset ConnectedAtUtc,
    DateTimeOffset LastSeenUtc,
    bool StreamAttached,
    bool Disconnected,
    DateTimeOffset? DisconnectedAtUtc,
    string? LastMethod,
    string? LastToolName);

/// <summary>Una chiamata di tool su una sessione: chi (sessione, client, correlazione dell'host), quale tool, quando. Senza argomenti.</summary>
public sealed record McpToolActivity(string SessionId, string Tool, string? ClientName, string? HostSessionId, DateTimeOffset At);
