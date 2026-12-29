using System.Globalization;
using System.Text.Json;
using GECO.Omni.Workforce.Domain;
using GECO.Omni.Workforce.Orchestration;
using GECO.Omni.Workforce.Registry;

namespace GECO.Omni.Workforce.ControlPlane;

/// <summary>
/// I trigger a orario degli agenti (doc 05, <c>trigger: [{ cron, compito }]</c>): a ogni giro mette nel bus il compito degli orari scaduti negli ultimi <see cref="Grace"/>. L'id del messaggio è
/// determinato da agente e orario (<c>cron_&lt;agente&gt;_&lt;aaaammggHHmm&gt;</c>): il bus non accoda due volte lo stesso id, quindi un riavvio, due giri ravvicinati o due processi non duplicano mai
/// il briefing delle 7:00. Il compito è emesso a nome del CEO (è un suo ordine permanente): l'esito torna a lui. Se il control plane era spento all'ora prevista il compito parte comunque, purché siano passate meno di <see cref="Grace"/>; oltre, quell'ora è persa (un briefing del
/// mattino alle 15 non serve) e lo si segnala nel log.
/// </summary>
public sealed class CronTriggerService
{
    /// <summary>Quanto dopo l'ora prevista un trigger mancato può ancora partire.</summary>
    public static readonly TimeSpan Grace = TimeSpan.FromHours(2);

    private readonly ManifestRegistry _registry;
    private readonly IAgentBus _bus;
    private readonly TimeZoneInfo _zone;
    private readonly TimeProvider _time;
    private DateTimeOffset? _lastRun;

    /// <summary>Crea il servizio.</summary>
    public CronTriggerService(ManifestRegistry registry, IAgentBus bus, TimeZoneInfo zone, TimeProvider? time = null)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _bus = bus ?? throw new ArgumentNullException(nameof(bus));
        _zone = zone ?? throw new ArgumentNullException(nameof(zone));
        _time = time ?? TimeProvider.System;
    }

    /// <summary>Un giro: mette nel bus i compiti degli orari scaduti. Restituisce gli id dei messaggi proposti (anche quelli già presenti).</summary>
    public async Task<IReadOnlyList<string>> RunOnceAsync(CancellationToken ct = default)
    {
        var now = _time.GetUtcNow();
        // Si guarda indietro di Grace; dall'ultimo giro in poi non c'è altro da cercare, ma il bus deduplica, quindi la finestra piena è sicura anche dopo un riavvio.
        var from = now - Grace;
        var proposed = new List<string>();
        foreach (var manifest in _registry.Manifests)
        {
            var record = _registry.Find(manifest.Tenant, manifest.Id);
            if (record is null || record.State is not (AgentState.Active or AgentState.Probation))
                continue;
            foreach (var trigger in manifest.CronTriggers())
            {
                var schedule = CronSchedule.Parse(trigger.Expression);
                foreach (var slot in schedule.Occurrences(from, now, _zone))
                {
                    var id = $"cron_{manifest.Id}_{slot.UtcDateTime.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture)}";
                    var message = new BusMessage(id, id, Ids.New("spn"), null, id, manifest.Tenant, BusAddress.User, BusAddress.Agent(manifest.Id), MessageType.Task,
                        NotificationPriority.Normal, TrustLevel.Internal, JsonSerializer.SerializeToElement(new { testo = trigger.Task, origine = "trigger a orario", orario = trigger.Expression }),
                        null, null, null, now);
                    var result = await _bus.PublishAsync(message, ct).ConfigureAwait(false);
                    if (result.Accepted)
                        proposed.Add(id);
                }
            }
        }
        _lastRun = now;
        return proposed;
    }

    /// <summary>L'ultimo giro eseguito (per <c>/oggi</c> e la diagnostica).</summary>
    public DateTimeOffset? LastRun => _lastRun;
}
