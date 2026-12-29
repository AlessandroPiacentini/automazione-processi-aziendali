using System.Globalization;
using System.Text;
using GECO.Omni.Workforce.Domain;
using Microsoft.Extensions.Logging;

namespace GECO.Omni.Workforce.Orchestration.Gateway;

/// <summary>
/// Consegna al CEO ciò che il bus ha per lui (corsia <see cref="AddressKind.User"/>), con le regole di doc 07 §5:
/// <c>urgent</c> subito e con suono, <c>normal</c> subito, <c>low</c> e gli avanzamenti nel <b>digest</b> (ogni <see cref="GatewayOptions.DigestInterval"/>),
/// in <b>Non disturbare</b> passa solo l'urgente con suono (il resto in silenzio, le notifiche semplici rimandate alla fine della fascia).
/// Le domande e le richieste di approvazione portano i pulsanti e si ricordano nel <see cref="IChannelMessageMap"/>, così un reply torna all'agente giusto.
/// Consegna at-least-once: se l'invio fallisce il messaggio rientra in coda, e dopo i tentativi massimi finisce in dead letter (audit).
/// </summary>
public sealed class OutboundPump
{
    private readonly IAgentBus _bus;
    private readonly IUserChannel _channel;
    private readonly IChannelMessageMap _map;
    private readonly MessageFormatter _formatter;
    private readonly GatewayOptions _options;
    private readonly TimeProvider _time;
    private readonly ILogger<OutboundPump>? _logger;

    /// <summary>Compone il pump.</summary>
    public OutboundPump(IAgentBus bus, IUserChannel channel, IChannelMessageMap map, MessageFormatter formatter, GatewayOptions options, TimeProvider? time = null, ILogger<OutboundPump>? logger = null)
    {
        _bus = bus ?? throw new ArgumentNullException(nameof(bus));
        _channel = channel ?? throw new ArgumentNullException(nameof(channel));
        _map = map ?? throw new ArgumentNullException(nameof(map));
        _formatter = formatter ?? throw new ArgumentNullException(nameof(formatter));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _time = time ?? TimeProvider.System;
        _logger = logger;
    }

    /// <summary>Gira finché <paramref name="ct"/> non viene annullato.</summary>
    public async Task RunAsync(TimeSpan interval, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (await PumpOnceAsync(ct).ConfigureAwait(false) > 0)
                    continue;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Errore nel pump verso il CEO");
            }

            try { await Task.Delay(interval, _time, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>Consegna i messaggi pronti; restituisce quanti ne ha presi in carico.</summary>
    public async Task<int> PumpOnceAsync(CancellationToken ct = default)
    {
        var leased = await _bus.LeaseAsync(AddressKind.User, _options.PumpBatchSize, TimeSpan.FromMinutes(2), ct).ConfigureAwait(false);
        var digest = new List<BusMessage>();
        var now = _time.GetUtcNow();

        foreach (var m in leased)
        {
            try
            {
                if (IsDigestCandidate(m))
                {
                    if (NextBoundary(m.CreatedAt) > now)
                        await _bus.DeferAsync(m.Id, NextBoundary(m.CreatedAt), ct).ConfigureAwait(false);
                    else
                        digest.Add(m);
                    continue;
                }

                if (m.Type == MessageType.Notify && m.Priority != NotificationPriority.Urgent && InDoNotDisturb(now) && DoNotDisturbEnd(now) is { } end)
                {
                    await _bus.DeferAsync(m.Id, end, ct).ConfigureAwait(false);
                    continue;
                }

                await DeliverAsync(m, now, ct).ConfigureAwait(false);
                await _bus.AckAsync(m.Id, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "Consegna di {Message} al CEO fallita", m.Id);
                await _bus.NackAsync(m.Id, ex.GetType().Name + ": " + ex.Message, CancellationToken.None).ConfigureAwait(false);
            }
        }

        if (digest.Count > 0)
            await DeliverDigestAsync(digest, now, ct).ConfigureAwait(false);
        return leased.Count;
    }

    private static bool IsDigestCandidate(BusMessage m) =>
        (m.Type == MessageType.Notify && m.Priority == NotificationPriority.Low) || m.Type == MessageType.Progress;

    private async Task DeliverAsync(BusMessage m, DateTimeOffset now, CancellationToken ct)
    {
        // Il direttore che passa il lavoro non ripete nulla: da lì parla direttamente chi lo prende in carico (un solo messaggio al CEO, non due).
        if (m.Type == MessageType.Complete && m.Payload.ValueKind == System.Text.Json.JsonValueKind.Object && m.Payload.TryGetProperty("esito", out var outcome)
            && outcome.ValueKind == System.Text.Json.JsonValueKind.String && outcome.GetString()!.Trim() == MessageFormatter.SilentCompletion)
            return;

        var silent = m.Priority != NotificationPriority.Urgent && InDoNotDisturb(now);
        var buttons = Buttons(m);
        var id = await _channel.SendAsync(new OutboundMessage(_formatter.Render(m), buttons, silent), ct).ConfigureAwait(false);

        if (m.CorrelationId is not null && m.Type is MessageType.Ask or MessageType.ApprovalRequest)
            await _map.RememberAsync(id, new ChannelLink(m.Type == MessageType.Ask ? ChannelLinkKind.Ask : ChannelLinkKind.Approval, m.CorrelationId, m.Tenant), ct).ConfigureAwait(false);
    }

    private async Task DeliverDigestAsync(List<BusMessage> items, DateTimeOffset now, CancellationToken ct)
    {
        var sb = new StringBuilder($"📋 Riepilogo ({items.Count.ToString(CultureInfo.InvariantCulture)})");
        foreach (var m in items.OrderBy(i => i.CreatedAt))
            sb.Append('\n').Append("• ").Append(_formatter.Local(m.CreatedAt)).Append(' ').Append(Line(m));
        var text = sb.ToString();
        if (text.Length > _options.MaxTextLength)
            text = text[.._options.MaxTextLength] + "…";

        try
        {
            await _channel.SendAsync(new OutboundMessage(text, [], Silent: true), ct).ConfigureAwait(false);
            foreach (var m in items)
                await _bus.AckAsync(m.Id, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger?.LogWarning(ex, "Invio del riepilogo al CEO fallito");
            foreach (var m in items)
                await _bus.NackAsync(m.Id, ex.GetType().Name, CancellationToken.None).ConfigureAwait(false);
        }
        _ = now;
    }

    private string Line(BusMessage m)
    {
        var who = _formatter.Header(m, string.Empty).Trim();
        var body = m.Payload.TryGetProperty(m.Type == MessageType.Progress ? "stato" : "testo", out var t) && t.ValueKind == System.Text.Json.JsonValueKind.String ? t.GetString()! : string.Empty;
        return who + ": " + MessageFormatter.Clean(body, 200);
    }

    private static IReadOnlyList<IReadOnlyList<ChannelButton>> Buttons(BusMessage m)
    {
        if (m.CorrelationId is null)
            return [];
        if (m.Type == MessageType.ApprovalRequest)
        {
            return
            [
                [new ChannelButton("✅ Approva", $"ap:{m.CorrelationId}:y"), new ChannelButton("✏️ Modifica", $"ap:{m.CorrelationId}:e"), new ChannelButton("❌ Rifiuta", $"ap:{m.CorrelationId}:n")],
                [new ChannelButton("🔎 Dettagli", $"ap:{m.CorrelationId}:d")],
            ];
        }

        if (m.Type == MessageType.Ask && m.Payload.ValueKind == System.Text.Json.JsonValueKind.Object && m.Payload.TryGetProperty("opzioni", out var options) && options.ValueKind == System.Text.Json.JsonValueKind.Array)
        {
            var rows = new List<IReadOnlyList<ChannelButton>>();
            var row = new List<ChannelButton>();
            var i = 0;
            foreach (var o in options.EnumerateArray().Where(o => o.ValueKind == System.Text.Json.JsonValueKind.String))
            {
                row.Add(new ChannelButton(MessageFormatter.Clean(o.GetString()!, 40), $"an:{m.CorrelationId}:{i++}"));
                if (row.Count == 2)
                {
                    rows.Add(row);
                    row = [];
                }
            }
            if (row.Count > 0)
                rows.Add(row);
            return rows;
        }
        return [];
    }

    // ───────────── ore ─────────────

    private bool InDoNotDisturb(DateTimeOffset now)
    {
        if (_options.DoNotDisturbStart is not { } start || _options.DoNotDisturbEnd is not { } end)
            return false;
        var local = TimeZoneInfo.ConvertTime(now, _options.Zone).TimeOfDay;
        return start <= end ? local >= start && local < end : local >= start || local < end;
    }

    private DateTimeOffset? DoNotDisturbEnd(DateTimeOffset now)
    {
        if (_options.DoNotDisturbEnd is not { } end)
            return null;
        var local = TimeZoneInfo.ConvertTime(now, _options.Zone);
        var candidate = local.Date + end;
        if (candidate <= local.DateTime)
            candidate = candidate.AddDays(1);
        return ToUtc(candidate);
    }

    private DateTimeOffset NextBoundary(DateTimeOffset t)
    {
        var local = TimeZoneInfo.ConvertTime(t, _options.Zone);
        var midnight = local.Date;
        var steps = (long)Math.Floor((local.DateTime - midnight).TotalSeconds / _options.DigestInterval.TotalSeconds) + 1;
        return ToUtc(midnight + TimeSpan.FromSeconds(steps * _options.DigestInterval.TotalSeconds));
    }

    private DateTimeOffset ToUtc(DateTime unspecifiedLocal)
    {
        var local = DateTime.SpecifyKind(unspecifiedLocal, DateTimeKind.Unspecified);
        if (_options.Zone.IsInvalidTime(local))
            local = local.AddHours(1); // l'ora che non esiste (cambio ora legale): la prima valida
        return new DateTimeOffset(local, _options.Zone.GetUtcOffset(local)).ToUniversalTime();
    }
}
