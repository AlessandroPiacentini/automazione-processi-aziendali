using System.Text.Json;
using System.Text.Json.Nodes;
using GECO.Omni.Workforce.Domain;
using GECO.Omni.Workforce.Registry;
using Microsoft.Extensions.Logging;

namespace GECO.Omni.Workforce.Orchestration.Gateway;

/// <summary>
/// Il Gateway verso il CEO, lato ingresso (doc 03 §2, FR-001/003/004/005/051): riceve testo e pulsanti dal canale e li trasforma in
/// messaggi del bus, <b>mai</b> in azioni dirette. Un unico utente è ascoltato (NFR-005): ogni altro mittente è ignorato e segnalato.
/// <list type="number">
/// <item>reply o pulsante su un messaggio con thread → torna all'agente mittente, <b>senza classificatore</b> (livello 1, 0 token);</item>
/// <item><c>/comando</c> → <see cref="CommandHandler"/> (0 token);</item>
/// <item>altro → <see cref="MessageRouter"/>.</item>
/// </list>
/// Un'approvazione si decide <b>una volta sola</b> e solo finché la richiesta è aperta: il pulsante premuto in ritardo o due volte non cambia nulla.
/// </summary>
public sealed class CeoGateway : IInboundHandler
{
    private readonly IAgentBus _bus;
    private readonly ManifestRegistry _registry;
    private readonly IApprovalStore _approvals;
    private readonly IUserChannel _channel;
    private readonly IChannelMessageMap _map;
    private readonly IWorkforceAudit _audit;
    private readonly IPauseSwitch _pause;
    private readonly MessageRouter _router;
    private readonly CommandHandler _commands;
    private readonly MessageFormatter _formatter;
    private readonly GatewayOptions _options;
    private readonly TimeProvider _time;
    private readonly ILogger<CeoGateway>? _logger;

    /// <summary>Compone il Gateway.</summary>
    public CeoGateway(IAgentBus bus, ManifestRegistry registry, IApprovalStore approvals, IUserChannel channel, IChannelMessageMap map, IWorkforceAudit audit,
        IPauseSwitch pause, MessageRouter router, CommandHandler commands, MessageFormatter formatter, GatewayOptions options, TimeProvider? time = null, ILogger<CeoGateway>? logger = null)
    {
        _bus = bus ?? throw new ArgumentNullException(nameof(bus));
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _approvals = approvals ?? throw new ArgumentNullException(nameof(approvals));
        _channel = channel ?? throw new ArgumentNullException(nameof(channel));
        _map = map ?? throw new ArgumentNullException(nameof(map));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _pause = pause ?? throw new ArgumentNullException(nameof(pause));
        _router = router ?? throw new ArgumentNullException(nameof(router));
        _commands = commands ?? throw new ArgumentNullException(nameof(commands));
        _formatter = formatter ?? throw new ArgumentNullException(nameof(formatter));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _time = time ?? TimeProvider.System;
        _logger = logger;
    }

    /// <inheritdoc />
    public async ValueTask HandleAsync(InboundEvent inbound, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(inbound);
        var user = inbound switch { InboundText t => t.ChannelUserId, InboundCallback c => c.ChannelUserId, _ => string.Empty };
        if (!string.Equals(user, _options.CeoChannelUserId, StringComparison.Ordinal))
        {
            await _audit.AppendAsync(new WorkforceAuditEvent(_options.DefaultTenant, "system:gateway", AuditEventTypes.SecurityAlert, "channel", "inbound",
                Data: Obj(("motivo", "mittente non autorizzato"), ("tipo", inbound.GetType().Name)), Outcome: "ignored"), ct).ConfigureAwait(false);
            return;
        }

        try
        {
            switch (inbound)
            {
                case InboundText text:
                    await HandleTextAsync(text, ct).ConfigureAwait(false);
                    break;
                case InboundCallback callback:
                    await HandleCallbackAsync(callback, ct).ConfigureAwait(false);
                    break;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger?.LogError(ex, "Errore trattando un evento del CEO");
            await TrySayAsync("⚠️ Mi scusi, Sir: non sono riuscito a trattare quel messaggio. Riprovi fra poco.", ct).ConfigureAwait(false);
        }
    }

    // ───────────── testo ─────────────

    private async ValueTask HandleTextAsync(InboundText t, CancellationToken ct)
    {
        var text = t.Text.Trim();
        if (text.Length == 0)
            return;
        if (text.Length > 8000)
            text = text[..8000];

        await _audit.AppendAsync(new WorkforceAuditEvent(_options.DefaultTenant, "ceo", text.StartsWith('/') ? AuditEventTypes.UserCommand : AuditEventTypes.UserMessage, "channel", t.ChannelMessageId,
            Data: Obj(("lunghezza", text.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("vocale", t.FromVoice.ToString()), ("reply", t.ReplyToChannelMessageId is not null ? "sì" : "no"), ("inizio", text.StartsWith('/') ? text.Split(' ')[0] : null))), ct).ConfigureAwait(false);

        // 1) reply a un messaggio con thread: torna all'agente mittente, senza classificatore (FR-004)
        if (t.ReplyToChannelMessageId is not null && await _map.FindAsync(t.ReplyToChannelMessageId, ct).ConfigureAwait(false) is { } link)
        {
            switch (link.Kind)
            {
                case ChannelLinkKind.Ask:
                    await AnswerAsync(link.CorrelationId, text, null, t.ReplyToChannelMessageId, ct).ConfigureAwait(false);
                    return;
                case ChannelLinkKind.Approval:
                    await DecideApprovalAsync(link.CorrelationId, ApprovalStatus.Modified, text, t.ReplyToChannelMessageId, null, ct).ConfigureAwait(false);
                    return;
                case ChannelLinkKind.ApprovalCorrection:
                    await DecideApprovalAsync(link.CorrelationId, ApprovalStatus.Modified, text, link.Text, t.ReplyToChannelMessageId, ct).ConfigureAwait(false);
                    return;
            }
        }

        // 2) comando
        if (text.StartsWith('/'))
        {
            var result = await _commands.HandleAsync(text, ct).ConfigureAwait(false);
            await _channel.SendAsync(new OutboundMessage(result.Text, result.Buttons), ct).ConfigureAwait(false);
            if (result.TaskFor is { } task)
                await PublishTaskAsync(task.AgentId, task.Text, ct).ConfigureAwait(false);
            return;
        }

        // 2b) c'è UNA sola domanda aperta e questo è testo libero (non un comando né un @agente): è la risposta, anche se non hai usato «rispondi» di Telegram.
        // Con più domande aperte non si indovina: serve rispondere al messaggio giusto o scegliere un pulsante.
        if (!text.StartsWith('@') && await SingleOpenQuestionAsync(ct).ConfigureAwait(false) is { } open
            && await AnswerOpenQuestionAsync(open, text, ct).ConfigureAwait(false))
        {
            await _channel.SendAsync(OutboundMessage.Plain($"💬 Ricevuto, Sir: ho girato la sua risposta a {(open.From.Kind == AddressKind.Agent ? NameOf(open.From.Id!) : "l'agente")}.", silent: true), ct).ConfigureAwait(false);
            return;
        }

        // 3-5) router
        await RouteAsync(text, ct).ConfigureAwait(false);
    }

    private async ValueTask<bool> AnswerOpenQuestionAsync(BusMessage open, string text, CancellationToken ct)
    {
        // il messaggio della domanda sul canale (per chiuderlo con «Ha risposto»): se non si trova, la risposta vale comunque
        var ids = await _map.FindByCorrelationAsync(open.CorrelationId!, ct).ConfigureAwait(false);
        return await AnswerAsync(open.CorrelationId!, text, null, ids.Count > 0 ? ids[0] : null, ct).ConfigureAwait(false);
    }

    private async ValueTask<BusMessage?> SingleOpenQuestionAsync(CancellationToken ct)
    {
        var now = _time.GetUtcNow();
        var open = (await _bus.ListOpenRequestsAsync(_options.DefaultTenant, ct).ConfigureAwait(false))
            .Where(r => r.Type == MessageType.Ask && r.From.Kind == AddressKind.Agent && (r.ExpiresAt is null || r.ExpiresAt > now) && r.CorrelationId is not null)
            .Take(2).ToList();
        return open.Count == 1 ? open[0] : null;
    }

    private async ValueTask RouteAsync(string text, CancellationToken ct)
    {
        var decision = await _router.RouteAsync(text, ct).ConfigureAwait(false);
        await _audit.AppendAsync(new WorkforceAuditEvent(_options.DefaultTenant, "system:router", AuditEventTypes.Routed, "router", decision.Kind.ToString(),
            Data: Obj(("livello", decision.Level), ("destinatario", decision.AgentId)), Outcome: decision.Kind == RouteKind.Agent ? "ok" : "ask"), ct).ConfigureAwait(false);

        switch (decision.Kind)
        {
            case RouteKind.Agent:
                var delivered = await PublishTaskAsync(decision.AgentId!, decision.Text, ct).ConfigureAwait(false);
                if (delivered && decision.Level != "front-door") // al direttore si parla e basta: nessuna ricevuta, risponde lui
                    await _channel.SendAsync(OutboundMessage.Plain($"📨 Ho passato la richiesta a {NameOf(decision.AgentId!)}, Sir." + (_pause.IsPaused(_options.DefaultTenant, decision.AgentId!) ? " Al momento è in pausa: partirà alla ripresa." : string.Empty), silent: true), ct).ConfigureAwait(false);
                break;

            case RouteKind.Ambiguous:
                var routeId = Guid.NewGuid().ToString("N")[..8];
                var rows = decision.Candidates.Select(c => (IReadOnlyList<ChannelButton>)[new ChannelButton(MessageFormatter.Clean(c.Name, 40), $"rt:{routeId}:{c.AgentId}")]).ToList();
                rows.Add([new ChannelButton("Annulla", CommandHandler.Cancel)]);
                var id = await _channel.SendAsync(new OutboundMessage("A chi lo giro?", rows), ct).ConfigureAwait(false);
                await _map.RememberAsync(id, new ChannelLink(ChannelLinkKind.PendingRoute, routeId, _options.DefaultTenant, decision.Text), ct).ConfigureAwait(false);
                break;

            default:
                await _channel.SendAsync(OutboundMessage.Plain("Sir, al momento nessun agente è in servizio per questa richiesta."), ct).ConfigureAwait(false);
                break;
        }
    }

    // ───────────── pulsanti ─────────────

    private async ValueTask HandleCallbackAsync(InboundCallback c, CancellationToken ct)
    {
        var parts = c.Data.Split(':', 3);
        string toast;
        try
        {
            toast = parts[0] switch
            {
                "ap" when parts.Length == 3 && IsThread(parts[1]) => await ApprovalButtonAsync(parts[1], parts[2], c, ct).ConfigureAwait(false),
                "an" when parts.Length == 3 && IsThread(parts[1]) && int.TryParse(parts[2], out var index) && index is >= 0 and < 20 => await AnswerButtonAsync(parts[1], index, c, ct).ConfigureAwait(false),
                "rt" when parts.Length == 3 && parts[1].Length == 8 => await RouteButtonAsync(parts[1], parts[2], c, ct).ConfigureAwait(false),
                "cf" => await ConfirmAsync(c, ct).ConfigureAwait(false),
                _ => "Pulsante non valido.",
            };
        }
        finally
        {
            // Telegram tiene il pulsante «in caricamento» finché non si risponde: si risponde sempre.
        }
        await _channel.AcknowledgeAsync(c.CallbackId, toast, ct).ConfigureAwait(false);
    }

    private async ValueTask<string> ApprovalButtonAsync(string thread, string action, InboundCallback c, CancellationToken ct)
    {
        switch (action)
        {
            case "y": return await DecideApprovalAsync(thread, ApprovalStatus.Approved, null, c.ChannelMessageId, null, ct).ConfigureAwait(false);
            case "n": return await DecideApprovalAsync(thread, ApprovalStatus.Rejected, null, c.ChannelMessageId, null, ct).ConfigureAwait(false);
            case "e":
                var prompt = await _channel.SendAsync(new OutboundMessage("✏️ Scrivi come vuoi che sia fatto (rispondi a questo messaggio).", [], ReplyToChannelMessageId: c.ChannelMessageId, ForceReply: true), ct).ConfigureAwait(false);
                await _map.RememberAsync(prompt, new ChannelLink(ChannelLinkKind.ApprovalCorrection, thread, _options.DefaultTenant, c.ChannelMessageId), ct).ConfigureAwait(false);
                return "Scrivi la correzione.";
            case "d":
                var request = await _bus.FindRequestAsync(thread, ct).ConfigureAwait(false);
                if (request is null)
                    return "Richiesta non trovata.";
                await _channel.SendAsync(new OutboundMessage(_formatter.Details(request), [], ReplyToChannelMessageId: c.ChannelMessageId), ct).ConfigureAwait(false);
                return "Dettagli inviati.";
            default:
                return "Pulsante non valido.";
        }
    }

    private async ValueTask<string> AnswerButtonAsync(string thread, int index, InboundCallback c, CancellationToken ct)
    {
        var request = await _bus.FindOpenRequestAsync(thread, ct).ConfigureAwait(false);
        if (request is null || request.Type != MessageType.Ask)
            return "Domanda non più aperta.";
        var options = request.Payload.ValueKind == JsonValueKind.Object && request.Payload.TryGetProperty("opzioni", out var o) && o.ValueKind == JsonValueKind.Array
            ? o.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToList()
            : [];
        if (index >= options.Count)
            return "Opzione non valida.";
        return await AnswerAsync(thread, options[index], index, c.ChannelMessageId, ct).ConfigureAwait(false) ? "Risposta inviata." : "Domanda non più aperta.";
    }

    private async ValueTask<string> RouteButtonAsync(string routeId, string agentId, InboundCallback c, CancellationToken ct)
    {
        var link = await _map.FindAsync(c.ChannelMessageId, ct).ConfigureAwait(false);
        if (link is not { Kind: ChannelLinkKind.PendingRoute } || link.CorrelationId != routeId || link.Text is null)
            return "Richiesta non più valida.";
        if (!_router.Targets().Any(t => t.AgentId == agentId))
            return "Quell'agente non è disponibile.";

        await _map.ForgetAsync(c.ChannelMessageId, ct).ConfigureAwait(false); // una scelta sola: un secondo clic non duplica il compito
        var delivered = await PublishTaskAsync(agentId, link.Text, ct).ConfigureAwait(false);
        await _channel.CloseAsync(c.ChannelMessageId, delivered ? $"📨 Ho passato la richiesta a {NameOf(agentId)}, Sir." : "Mi dispiace, Sir: non sono riuscito a inviarlo.", ct).ConfigureAwait(false);
        return delivered ? "Inviato." : "Non inviato.";
    }

    private async ValueTask<string> ConfirmAsync(InboundCallback c, CancellationToken ct)
    {
        switch (c.Data)
        {
            case CommandHandler.ConfirmPauseAll:
                _pause.PauseAll("ceo");
                await _audit.AppendAsync(new WorkforceAuditEvent(_options.DefaultTenant, "ceo", AuditEventTypes.ConfigChanged, "pause", "all", Data: Obj(("stato", "in pausa")), Outcome: "paused"), ct).ConfigureAwait(false);
                await _channel.CloseAsync(c.ChannelMessageId, "⏸ Come desidera: l'intera organizzazione è in pausa. Con /riprendi tutti la faccio ripartire.", ct).ConfigureAwait(false);
                return "In pausa.";
            case CommandHandler.ConfirmResumeAll:
                _pause.ResumeAll("ceo");
                await _audit.AppendAsync(new WorkforceAuditEvent(_options.DefaultTenant, "ceo", AuditEventTypes.ConfigChanged, "pause", "all", Data: Obj(("stato", "attiva")), Outcome: "resumed"), ct).ConfigureAwait(false);
                await _channel.CloseAsync(c.ChannelMessageId, "▶️ L'organizzazione è di nuovo al lavoro, Sir.", ct).ConfigureAwait(false);
                return "Ripartita.";
            case CommandHandler.Cancel:
                if (await _map.FindAsync(c.ChannelMessageId, ct).ConfigureAwait(false) is not null)
                    await _map.ForgetAsync(c.ChannelMessageId, ct).ConfigureAwait(false);
                await _channel.CloseAsync(c.ChannelMessageId, "Come desidera, annullato.", ct).ConfigureAwait(false);
                return "Come desidera, annullato.";
            default:
                return "Pulsante non valido.";
        }
    }

    // ───────────── decisioni ─────────────

    private async ValueTask<bool> AnswerAsync(string thread, string answer, int? option, string? channelMessageId, CancellationToken ct)
    {
        var request = await _bus.FindOpenRequestAsync(thread, ct).ConfigureAwait(false);
        if (request is null || request.Type != MessageType.Ask)
        {
            await TrySayAsync("⌛ Mi dispiace, Sir: quella domanda non è più aperta.", ct).ConfigureAwait(false);
            return false;
        }

        var payload = new JsonObject { ["risposta"] = answer };
        if (option is { } i)
            payload["opzione_scelta"] = i;
        var result = await _bus.PublishAsync(Reply(request, MessageType.Answer, payload), ct).ConfigureAwait(false);
        if (!result.Accepted)
        {
            await TrySayAsync("⌛ Mi dispiace, Sir: quella domanda non è più aperta.", ct).ConfigureAwait(false);
            return false;
        }

        if (channelMessageId is not null)
        {
            await _channel.CloseAsync(channelMessageId, _formatter.Render(request) + "\n✔ Ha risposto: " + MessageFormatter.Clean(answer, 200), ct).ConfigureAwait(false);
            await _map.ForgetAsync(channelMessageId, ct).ConfigureAwait(false);
        }
        return true;
    }

    private async ValueTask<string> DecideApprovalAsync(string thread, ApprovalStatus status, string? note, string? originalMessageId, string? promptMessageId, CancellationToken ct)
    {
        var now = _time.GetUtcNow();
        var record = await _approvals.GetAsync(thread, ct).ConfigureAwait(false);
        var request = await _bus.FindOpenRequestAsync(thread, ct).ConfigureAwait(false);
        if (record is null)
            return await ToastAsync("Richiesta sconosciuta.", ct).ConfigureAwait(false);
        if (request is null)
        {
            // Chiusa senza esito del CEO = scaduta. Se invece è già stata decisa (doppio clic) non si tocca: un'approvazione data resta tale.
            if (record.Status != ApprovalStatus.Pending)
                return await ToastAsync("Già gestita.", ct).ConfigureAwait(false);
            await _approvals.MarkExpiredAsync(thread, now, ct).ConfigureAwait(false);
            return await ToastAsync("⌛ Richiesta scaduta: l'azione non verrà eseguita.", ct).ConfigureAwait(false);
        }
        if (!await _approvals.DecideAsync(thread, status, "ceo", note, now, ct).ConfigureAwait(false))
            return await ToastAsync("Già gestita (o scaduta).", ct).ConfigureAwait(false);

        var verdict = status switch { ApprovalStatus.Approved => "approvato", ApprovalStatus.Rejected => "rifiutato", _ => "modificato" };
        var payload = new JsonObject { ["esito"] = verdict };
        if (!string.IsNullOrWhiteSpace(note))
            payload["modifiche"] = MessageFormatter.Clean(note, 2000);
        var published = await _bus.PublishAsync(Reply(request, MessageType.ApprovalResult, payload), ct).ConfigureAwait(false);
        if (!published.Accepted)
            _logger?.LogWarning("Esito dell'approvazione {Thread} non accettato dal bus: {Reason}", thread, published.Reason);

        await _audit.AppendAsync(new WorkforceAuditEvent(record.Agent.TenantId, "ceo",
            status switch { ApprovalStatus.Approved => AuditEventTypes.ApprovalGranted, ApprovalStatus.Rejected => AuditEventTypes.ApprovalDenied, _ => AuditEventTypes.ApprovalModified },
            "approval", thread, record.TraceId, Data: Obj(("agente", record.Agent.AgentId), ("capability", record.Capability), ("tool", record.ToolName), ("argsHash", record.ArgumentsHash)),
            Decision: new DecisionRecord(note is null ? $"Il CEO ha {verdict} la richiesta." : "Il CEO ha chiesto una modifica: " + MessageFormatter.Clean(note, 300), [], [request.Id]), Outcome: verdict), ct).ConfigureAwait(false);

        var stamp = $"\n{(status == ApprovalStatus.Approved ? "✅ Approvata" : status == ApprovalStatus.Rejected ? "❌ Rifiutata" : "✏️ Modificata")} alle {_formatter.Local(now)}";
        foreach (var id in new[] { originalMessageId, promptMessageId }.Where(i => i is not null).Distinct())
        {
            await _channel.CloseAsync(id!, _formatter.Render(request) + stamp, ct).ConfigureAwait(false);
            await _map.ForgetAsync(id!, ct).ConfigureAwait(false);
        }
        return verdict switch { "approvato" => "Approvata ✅", "rifiutato" => "Rifiutata ❌", _ => "Modifica inviata ✏️" };
    }

    private async ValueTask<string> ToastAsync(string text, CancellationToken ct)
    {
        await TrySayAsync(text, ct).ConfigureAwait(false);
        return text;
    }

    // ───────────── messaggi ─────────────

    private BusMessage Reply(BusMessage request, MessageType type, JsonObject payload) =>
        new(Ids.New("msg"), request.TraceId, Ids.New("spn"), request.SpanId, request.CorrelationId, request.Tenant, BusAddress.User, request.From, type, NotificationPriority.Normal,
            TrustLevel.Internal, JsonSerializer.SerializeToElement(payload), null, null, null, _time.GetUtcNow());

    private async ValueTask<bool> PublishTaskAsync(string agentId, string text, CancellationToken ct)
    {
        var thread = Ids.New("thr");
        var message = new BusMessage(Ids.New("msg"), Ids.New("trc"), Ids.New("spn"), null, thread, _options.DefaultTenant, BusAddress.User, BusAddress.Agent(agentId), MessageType.Task,
            NotificationPriority.Normal, TrustLevel.Internal, JsonSerializer.SerializeToElement(new { testo = text }), null, null, null, _time.GetUtcNow());
        var result = await _bus.PublishAsync(message, ct).ConfigureAwait(false);
        if (!result.Accepted)
            await TrySayAsync("Mi dispiace, Sir, non sono riuscito a inviarlo: " + MessageFormatter.Clean(result.Reason ?? "rifiutato", 200), ct).ConfigureAwait(false);
        return result.Accepted;
    }

    private string NameOf(string agentId) => _registry.FindManifest(_options.DefaultTenant, agentId)?.Nome ?? agentId;

    private async ValueTask TrySayAsync(string text, CancellationToken ct)
    {
        try { await _channel.SendAsync(OutboundMessage.Plain(text), ct).ConfigureAwait(false); }
        catch (Exception ex) when (ex is not OperationCanceledException) { _logger?.LogWarning(ex, "Messaggio al CEO non consegnato"); }
    }

    private static bool IsThread(string value) => value.StartsWith("thr_", StringComparison.Ordinal) && value.Length is > 8 and <= 40 && value.All(ch => char.IsAsciiLetterOrDigit(ch) || ch == '_');

    private static JsonElement Obj(params (string Key, string? Value)[] items)
    {
        var o = new JsonObject();
        foreach (var (k, v) in items)
            if (v is not null)
                o[k] = v;
        return JsonSerializer.SerializeToElement(o);
    }
}
