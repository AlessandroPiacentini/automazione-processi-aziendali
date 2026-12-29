using System.Text.Json;
using System.Text.Json.Nodes;
using GECO.Omni.Workforce.Registry;
using Microsoft.Extensions.Logging;

namespace GECO.Omni.Workforce.Orchestration.Gateway;

/// <summary>
/// Applica le scadenze (NFR-012, FR-007): una domanda o una richiesta di approvazione a cui il CEO non risponde in tempo si chiude e si
/// applica <c>onExpire</c>. L'agente viene <b>sempre</b> informato con un evento (così non resta ad aspettare): <c>skip</c> = lascia perdere,
/// <c>default_action</c> = usa la risposta predefinita, <c>escalate</c> = in più si scala al responsabile (o al CEO se non ne ha).
/// Un'approvazione scaduta non diventa mai un via libera. Il messaggio al CEO perde i pulsanti.
/// </summary>
public sealed class ExpiryWorker
{
    private readonly IAgentBus _bus;
    private readonly IApprovalStore _approvals;
    private readonly ManifestRegistry _registry;
    private readonly IUserChannel _channel;
    private readonly IChannelMessageMap _map;
    private readonly MessageFormatter _formatter;
    private readonly TimeProvider _time;
    private readonly ILogger<ExpiryWorker>? _logger;

    /// <summary>Compone il lavoratore.</summary>
    public ExpiryWorker(IAgentBus bus, IApprovalStore approvals, ManifestRegistry registry, IUserChannel channel, IChannelMessageMap map, MessageFormatter formatter, TimeProvider? time = null, ILogger<ExpiryWorker>? logger = null)
    {
        _bus = bus ?? throw new ArgumentNullException(nameof(bus));
        _approvals = approvals ?? throw new ArgumentNullException(nameof(approvals));
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _channel = channel ?? throw new ArgumentNullException(nameof(channel));
        _map = map ?? throw new ArgumentNullException(nameof(map));
        _formatter = formatter ?? throw new ArgumentNullException(nameof(formatter));
        _time = time ?? TimeProvider.System;
        _logger = logger;
    }

    /// <summary>Gira finché <paramref name="ct"/> non viene annullato.</summary>
    public async Task RunAsync(TimeSpan interval, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await RunOnceAsync(ct).ConfigureAwait(false); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex) { _logger?.LogError(ex, "Errore nel ciclo delle scadenze"); }

            try { await Task.Delay(interval, _time, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>Chiude ciò che è scaduto e applica <c>onExpire</c>; restituisce quanti ne ha chiusi.</summary>
    public async Task<int> RunOnceAsync(CancellationToken ct = default)
    {
        var now = _time.GetUtcNow();
        var expired = await _bus.CloseExpiredAsync(now, ct).ConfigureAwait(false);
        foreach (var m in expired)
        {
            try
            {
                await ApplyAsync(m, now, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger?.LogError(ex, "Scadenza di {Message} non applicata del tutto", m.Id);
            }
        }
        return expired.Count;
    }

    private async Task ApplyAsync(BusMessage m, DateTimeOffset now, CancellationToken ct)
    {
        if (m.Type == MessageType.ApprovalRequest && m.CorrelationId is not null)
            await _approvals.MarkExpiredAsync(m.CorrelationId, now, ct).ConfigureAwait(false);

        var action = m.OnExpire ?? ExpiryAction.Skip;
        if (m.From.Kind == AddressKind.Agent)
        {
            var payload = new JsonObject
            {
                ["tipo"] = "scaduta",
                ["richiesta"] = m.Type == MessageType.ApprovalRequest ? "approvazione" : "domanda",
                ["azione"] = action switch { ExpiryAction.DefaultAction => "default_action", ExpiryAction.Escalate => "escalate", _ => "skip" },
            };
            if (action == ExpiryAction.DefaultAction && m.Payload.ValueKind == JsonValueKind.Object && m.Payload.TryGetProperty("default", out var d) && d.ValueKind == JsonValueKind.String)
                payload["risposta_predefinita"] = d.GetString();
            if (m.Type == MessageType.ApprovalRequest)
                payload["nota"] = "Approvazione scaduta: NON eseguire l'azione.";

            await _bus.PublishAsync(System(m, MessageType.Event, m.From, payload), ct).ConfigureAwait(false);

            if (action == ExpiryAction.Escalate)
            {
                var manager = _registry.Find(m.Tenant, m.From.Id!)?.ReportsTo;
                var to = manager is null ? BusAddress.User : BusAddress.Agent(manager);
                var escalation = new JsonObject
                {
                    ["motivo"] = $"Il CEO non ha risposto in tempo a una {(m.Type == MessageType.ApprovalRequest ? "richiesta di approvazione" : "domanda")} di {m.From.Id}.",
                    ["cosa_serve"] = "Decidere come procedere senza la risposta del CEO.",
                    ["task_ref"] = m.CorrelationId,
                };
                await _bus.PublishAsync(System(m, MessageType.Escalate, to, escalation, withDecision: true), ct).ConfigureAwait(false);
            }
        }

        if (m.CorrelationId is not null)
        {
            foreach (var id in await _map.FindByCorrelationAsync(m.CorrelationId, ct).ConfigureAwait(false))
            {
                await _channel.CloseAsync(id, _formatter.Render(m) + "\n⌛ Scaduta senza risposta (" + (action switch { ExpiryAction.DefaultAction => "uso la risposta predefinita", ExpiryAction.Escalate => "scalata al responsabile", _ => "lasciata perdere" }) + ").", ct).ConfigureAwait(false);
                await _map.ForgetAsync(id, ct).ConfigureAwait(false);
            }
        }
    }

    private BusMessage System(BusMessage cause, MessageType type, BusAddress to, JsonObject payload, bool withDecision = false) =>
        new(Ids.New("msg"), cause.TraceId, Ids.New("spn"), cause.SpanId, cause.CorrelationId, cause.Tenant, BusAddress.SystemComponent("expiry"), to, type, NotificationPriority.Normal,
            TrustLevel.Internal, JsonSerializer.SerializeToElement(payload),
            withDecision ? new DecisionRecord("Scadenza della richiesta senza risposta del CEO: si applica onExpire=escalate.", [], [cause.Id]) : null, null, null, _time.GetUtcNow());
}
