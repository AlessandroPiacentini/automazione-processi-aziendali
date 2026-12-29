using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace GECO.Omni.Workforce.Gateway.Telegram;

/// <summary>Come il poller riceve e consegna.</summary>
public sealed class TelegramPollerOptions
{
    /// <summary>Durata del long polling (secondi).</summary>
    public int PollTimeoutSeconds { get; init; } = 25;

    /// <summary>File in cui ricorda l'ultimo aggiornamento trattato: dopo un riavvio non rilegge i messaggi già trattati.</summary>
    public string? OffsetFile { get; init; }

    /// <summary>Quanto aspetta dopo un errore prima di riprovare.</summary>
    public TimeSpan ErrorBackoff { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Dimensione massima di un vocale accettato.</summary>
    public long MaxVoiceBytes { get; init; } = 10 * 1024 * 1024;

    /// <summary>Durata massima di un vocale accettato (secondi).</summary>
    public int MaxVoiceSeconds { get; init; } = 180;
}

/// <summary>
/// Riceve gli aggiornamenti di Telegram (long polling: nessuna porta in ingresso) e li consegna all'<see cref="IInboundHandler"/>.
/// Ascolta <b>una sola persona</b>: gli aggiornamenti di altri utenti o di chat che non sono la chat privata del CEO non vengono trasformati
/// in testo né scaricati; sono consegnati al Gateway con l'id del mittente <b>reale</b>, che li scarta e li segnala (NFR-005).
/// I vocali del CEO (e solo i suoi) si scaricano, si trascrivono (FR-002) e arrivano come testo; se la trascrizione non è disponibile o non
/// riesce lo si dice al CEO, senza inventare nulla. L'offset è salvato dopo ogni aggiornamento: nessun messaggio viene trattato due volte.
/// </summary>
public sealed class TelegramPoller
{
    private readonly TelegramBotApi _api;
    private readonly IInboundHandler _handler;
    private readonly IUserChannel _channel;
    private readonly long _ceoUserId;
    private readonly IVoiceTranscriber? _voice;
    private readonly TelegramPollerOptions _options;
    private readonly ILogger<TelegramPoller>? _logger;
    private long _offset;

    /// <summary>Compone il poller.</summary>
    public TelegramPoller(TelegramBotApi api, IInboundHandler handler, IUserChannel channel, long ceoUserId, IVoiceTranscriber? voice = null, TelegramPollerOptions? options = null, ILogger<TelegramPoller>? logger = null)
    {
        _api = api ?? throw new ArgumentNullException(nameof(api));
        _handler = handler ?? throw new ArgumentNullException(nameof(handler));
        _channel = channel ?? throw new ArgumentNullException(nameof(channel));
        _ceoUserId = ceoUserId;
        _voice = voice;
        _options = options ?? new TelegramPollerOptions();
        _logger = logger;
        _offset = LoadOffset();
    }

    /// <summary>Gira finché <paramref name="ct"/> non viene annullato.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await PollOnceAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger?.LogWarning("Polling Telegram fallito: {Error}", ex is TelegramApiException ? ex.Message : ex.GetType().Name);
                try { await Task.Delay(_options.ErrorBackoff, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { return; }
            }
        }
    }

    /// <summary>Un giro di <c>getUpdates</c>: tratta gli aggiornamenti ricevuti e restituisce quanti sono.</summary>
    public async Task<int> PollOnceAsync(CancellationToken ct)
    {
        var updates = await _api.GetUpdatesAsync(_offset, _options.PollTimeoutSeconds, ct).ConfigureAwait(false);
        foreach (var update in updates)
        {
            var id = update.GetProperty("update_id").GetInt64();
            try
            {
                await DispatchAsync(update, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // un aggiornamento che non si riesce a trattare non deve bloccare la coda per sempre
                _logger?.LogError(ex, "Aggiornamento {Update} non trattato", id);
            }
            _offset = id + 1;
            SaveOffset();
        }
        return updates.Count;
    }

    private async Task DispatchAsync(JsonElement update, CancellationToken ct)
    {
        if (update.TryGetProperty("callback_query", out var cq))
        {
            var from = Id(cq.GetProperty("from"));
            var inPrivateChat = cq.TryGetProperty("message", out var cm) && cm.TryGetProperty("chat", out var cc) && cc.TryGetProperty("type", out var ct2) && ct2.GetString() == "private";
            if (!inPrivateChat)
                from = "fuori-dalla-chat-privata:" + from; // un pulsante premuto in un gruppo non decide nulla: il Gateway lo scarta e lo segnala
            var data = cq.TryGetProperty("data", out var d) ? d.GetString() ?? string.Empty : string.Empty;
            var msgId = cq.TryGetProperty("message", out var m) && m.TryGetProperty("message_id", out var mi) ? mi.GetInt64().ToString(CultureInfo.InvariantCulture) : string.Empty;
            await _handler.HandleAsync(new InboundCallback(from, cq.GetProperty("id").GetString() ?? string.Empty, msgId, data), ct).ConfigureAwait(false);
            return;
        }

        if (!update.TryGetProperty("message", out var message))
            return;
        var sender = message.TryGetProperty("from", out var f) ? Id(f) : string.Empty;
        var privateChat = message.TryGetProperty("chat", out var chat) && chat.TryGetProperty("type", out var type) && type.GetString() == "private";
        var messageId = message.GetProperty("message_id").GetInt64().ToString(CultureInfo.InvariantCulture);
        var replyTo = message.TryGetProperty("reply_to_message", out var reply) && reply.TryGetProperty("message_id", out var rid) ? rid.GetInt64().ToString(CultureInfo.InvariantCulture) : null;
        var isCeo = privateChat && sender == _ceoUserId.ToString(CultureInfo.InvariantCulture);

        if (!privateChat)
            sender = "fuori-dalla-chat-privata:" + sender; // i message_id di un'altra chat potrebbero collidere con quelli della chat del CEO

        if (message.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String)
        {
            await _handler.HandleAsync(new InboundText(sender, messageId, text.GetString() ?? string.Empty, replyTo), ct).ConfigureAwait(false);
            return;
        }

        if (message.TryGetProperty("voice", out var voice))
        {
            if (!isCeo)
            {
                // niente download né trascrizione per chi non è il CEO: si segnala e basta
                await _handler.HandleAsync(new InboundText(sender, messageId, "[vocale di un mittente non autorizzato]", replyTo), ct).ConfigureAwait(false);
                return;
            }
            await HandleVoiceAsync(voice, sender, messageId, replyTo, ct).ConfigureAwait(false);
        }
    }

    private async Task HandleVoiceAsync(JsonElement voice, string sender, string messageId, string? replyTo, CancellationToken ct)
    {
        if (_voice is null)
        {
            await Say("🎙 I vocali non sono ancora attivi su questo nodo: scrivimi il messaggio.", ct).ConfigureAwait(false);
            return;
        }
        var duration = voice.TryGetProperty("duration", out var du) && du.TryGetInt32(out var secs) ? secs : 0;
        if (duration > _options.MaxVoiceSeconds)
        {
            await Say($"🎙 Il vocale è troppo lungo (massimo {_options.MaxVoiceSeconds} secondi).", ct).ConfigureAwait(false);
            return;
        }

        string? transcript;
        try
        {
            var (stream, mime) = await _api.DownloadFileAsync(voice.GetProperty("file_id").GetString() ?? string.Empty, _options.MaxVoiceBytes, ct).ConfigureAwait(false);
            await using (stream)
                transcript = await _voice.TranscribeAsync(stream, voice.TryGetProperty("mime_type", out var mt) ? mt.GetString() ?? mime : mime, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger?.LogWarning("Trascrizione del vocale fallita: {Error}", ex is TelegramApiException ? ex.Message : ex.GetType().Name);
            transcript = null;
        }

        if (string.IsNullOrWhiteSpace(transcript))
        {
            await Say("🎙 Non sono riuscito a capire il vocale: puoi scriverlo o rimandarlo?", ct).ConfigureAwait(false);
            return;
        }
        await _handler.HandleAsync(new InboundText(sender, messageId, transcript.Trim(), replyTo, FromVoice: true), ct).ConfigureAwait(false);
    }

    private async Task Say(string text, CancellationToken ct)
    {
        try { await _channel.SendAsync(OutboundMessage.Plain(text), ct).ConfigureAwait(false); }
        catch (Exception ex) when (ex is not OperationCanceledException) { _logger?.LogWarning("Messaggio al CEO non consegnato: {Error}", ex.GetType().Name); }
    }

    private static string Id(JsonElement user) => user.TryGetProperty("id", out var id) ? id.GetInt64().ToString(CultureInfo.InvariantCulture) : string.Empty;

    private long LoadOffset()
    {
        try
        {
            return _options.OffsetFile is { } f && File.Exists(f) && long.TryParse(File.ReadAllText(f).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var v) ? v : 0;
        }
        catch (IOException)
        {
            return 0;
        }
    }

    private void SaveOffset()
    {
        if (_options.OffsetFile is not { } file)
            return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
            var temp = file + ".tmp";
            File.WriteAllText(temp, _offset.ToString(CultureInfo.InvariantCulture));
            File.Move(temp, file, overwrite: true);
        }
        catch (IOException ex)
        {
            _logger?.LogWarning("Offset di Telegram non salvato: {Error}", ex.GetType().Name);
        }
    }
}
