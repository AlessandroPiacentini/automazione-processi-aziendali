using System.Collections.Concurrent;
using System.Threading.Channels;
using GECO.Omni.Mcp.Abstractions;

namespace GECO.Omni.Mcp.Core.Server;

/// <summary>
/// Le notifiche in attesa di essere consegnate a ciascuna sessione.
///
/// <para>
/// <b>Perché una coda e non una scrittura diretta.</b> Chi produce la notizia sta servendo
/// un'altra richiesta HTTP — la <c>tools/call</c> che ha cambiato le carte in tavola — e lo
/// stream server→client di quella sessione è una <i>terza</i> connessione, tenuta aperta da un
/// altro thread. Scrivere là dentro dall'handler della POST significherebbe due scrittori sulla
/// stessa response: la coda è ciò che rende la consegna un fatto del proprietario dello stream.
/// </para>
///
/// <para>
/// La coda è limitata e <b>scarta la più vecchia</b>. Un client che non legge non deve poter far
/// crescere la memoria del server; e fra due notifiche vecchie e una nuova, quella che conta è
/// sempre la nuova — dicono tutte "quello che sapevi non vale più".
/// </para>
/// </summary>
public sealed class McpSessionOutbox : IMcpSessionNotifier
{
    private const int Capienza = 32;

    private readonly ConcurrentDictionary<string, Channel<string>> _code =
        new(StringComparer.Ordinal);

    public bool Notify(string sessionId, string method, object? parametri = null)
    {
        if (string.IsNullOrWhiteSpace(sessionId)) return false;

        // Solo se qualcuno ha aperto lo stream: creare la coda qui accumulerebbe messaggi per
        // sessioni che non li leggeranno mai.
        if (!_code.TryGetValue(sessionId, out var coda)) return false;

        var payload = JsonRpcCodec.SerializeNotification(method, parametri);
        return coda.Writer.TryWrite(payload);
    }

    /// <summary>
    /// Apre la coda di una sessione. Chiamato da chi prende in carico lo stream server→client;
    /// disporre il risultato la chiude e scarta ciò che era rimasto dentro.
    /// </summary>
    public Sottoscrizione Apri(string sessionId)
    {
        var coda = Channel.CreateBounded<string>(new BoundedChannelOptions(Capienza)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
        });
        _code[sessionId] = coda;
        return new Sottoscrizione(this, sessionId, coda.Reader);
    }

    private void Chiudi(string sessionId) => _code.TryRemove(sessionId, out _);

    /// <summary>Il diritto di leggere le notifiche di una sessione, per quanto dura lo stream.</summary>
    public sealed class Sottoscrizione : IDisposable
    {
        private readonly McpSessionOutbox _outbox;
        private readonly string _sessionId;

        internal Sottoscrizione(McpSessionOutbox outbox, string sessionId, ChannelReader<string> lettore)
        {
            _outbox = outbox;
            _sessionId = sessionId;
            Lettore = lettore;
        }

        public ChannelReader<string> Lettore { get; }

        public void Dispose() => _outbox.Chiudi(_sessionId);
    }
}
