using System.Globalization;
using System.Text.Json;
using GECO.Omni.Workforce.Domain;
using GECO.Omni.Workforce.Orchestration;
using GECO.Omni.Workforce.Registry;

namespace GECO.Omni.Workforce.ControlPlane;

/// <summary>
/// Invia al CEO il riepilogo giornaliero e quello settimanale agli orari indicati (cron, nel fuso del CEO). Idempotente come i trigger: l'id del messaggio è deterministico
/// (<c>report_daily_20261117</c>), quindi un riavvio nella stessa finestra non lo rimanda. Se il PC era spento all'ora, il riepilogo parte all'accensione purché sia entro
/// <see cref="Grace"/>. Non usa agenti né token.
/// </summary>
public sealed class ReportScheduler
{
    /// <summary>Per quanto tempo dopo l'orario un riepilogo mancato viene ancora inviato.</summary>
    public static readonly TimeSpan Grace = TimeSpan.FromHours(6);

    private readonly DigestBuilder _digest;
    private readonly IAgentBus _bus;
    private readonly string _tenant;
    private readonly CronSchedule _daily;
    private readonly CronSchedule? _weekly;
    private readonly TimeZoneInfo _zone;
    private readonly TimeProvider _time;
    private readonly TenantStore? _departments;
    private readonly string? _reportsDirectory;

    /// <summary>Compone il pianificatore.</summary>
    /// <param name="digest">Costruttore dei testi.</param>
    /// <param name="bus">Il bus su cui pubblicare.</param>
    /// <param name="tenant">Il tenant del CEO.</param>
    /// <param name="dailyCron">Quando mandare il riepilogo giornaliero.</param>
    /// <param name="weeklyCron">Quando mandare quello settimanale (null = mai).</param>
    /// <param name="zone">Fuso orario.</param>
    /// <param name="time">Orologio.</param>
    /// <param name="departments">I reparti di sviluppo: ognuno riceve il proprio riepilogo (e il documento settimanale) appena esce dallo stato «creato».</param>
    /// <param name="reportsDirectory">Dove scrivere i documenti settimanali dei reparti.</param>
    public ReportScheduler(DigestBuilder digest, IAgentBus bus, string tenant, string dailyCron, string? weeklyCron, TimeZoneInfo zone, TimeProvider? time = null,
        TenantStore? departments = null, string? reportsDirectory = null)
    {
        _departments = departments;
        _reportsDirectory = reportsDirectory;
        _digest = digest ?? throw new ArgumentNullException(nameof(digest));
        _bus = bus ?? throw new ArgumentNullException(nameof(bus));
        _tenant = tenant;
        _daily = CronSchedule.Parse(dailyCron);
        _weekly = string.IsNullOrWhiteSpace(weeklyCron) ? null : CronSchedule.Parse(weeklyCron);
        _zone = zone ?? throw new ArgumentNullException(nameof(zone));
        _time = time ?? TimeProvider.System;
    }

    /// <summary>Un giro: invia i riepiloghi dovuti. Restituisce gli id pubblicati.</summary>
    /// <param name="ct">Annullamento.</param>
    public async Task<IReadOnlyList<string>> RunOnceAsync(CancellationToken ct = default)
    {
        var now = _time.GetUtcNow();
        var sent = new List<string>();
        var targets = new List<(string Tenant, string? Label)> { (_tenant, null) };
        if (_departments is not null)
            targets.AddRange(_departments.All().Where(d => d.Status != TenantStatus.Created).Select(d => (d.Id, (string?)d.Nome)));
        foreach (var (tenant, label) in targets)
        {
            foreach (var slot in _daily.Occurrences(now - Grace, now, _zone))
                if (await SendAsync(tenant, label, "daily", slot, slot - TimeSpan.FromDays(1), weekly: false, ct).ConfigureAwait(false))
                    sent.Add(label is null ? "daily" : $"daily:{tenant}");
            if (_weekly is not null)
                foreach (var slot in _weekly.Occurrences(now - Grace, now, _zone))
                    if (await SendAsync(tenant, label, "weekly", slot, slot - TimeSpan.FromDays(7), weekly: true, ct).ConfigureAwait(false))
                        sent.Add(label is null ? "weekly" : $"weekly:{tenant}");
        }
        return sent;
    }

    private async Task<bool> SendAsync(string tenant, string? label, string kind, DateTimeOffset slot, DateTimeOffset from, bool weekly, CancellationToken ct)
    {
        var stamp = slot.UtcDateTime.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture);
        var id = label is null ? $"report_{kind}_{stamp}" : $"report_{kind}_{tenant}_{stamp}";
        var text = await _digest.BuildAsync(tenant, from, slot, weekly, ct).ConfigureAwait(false);
        if (label is not null)
        {
            text = $"🏢 {label}\n{text}";
            if (weekly && _reportsDirectory is not null)
            {
                // Il documento settimanale resta come file; il messaggio dice dove (scrittura idempotente: stesso slot, stesso nome).
                var document = await _digest.BuildWeeklyDocumentAsync(tenant, label, from, slot, ct).ConfigureAwait(false);
                var file = Path.Combine(_reportsDirectory, tenant, $"settimana-{TimeZoneInfo.ConvertTime(slot, _zone):yyyy-MM-dd}.md");
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                await File.WriteAllTextAsync(file, document, new System.Text.UTF8Encoding(false), ct).ConfigureAwait(false);
                text += $"\n📄 Documento: {file}";
            }
        }
        var message = new BusMessage(id, id, Ids.New("spn"), null, id, tenant, BusAddress.SystemComponent("reports"), BusAddress.User, MessageType.Notify,
            NotificationPriority.Low, TrustLevel.Internal, JsonSerializer.SerializeToElement(new { testo = text, categoria = "info" }), null, null, null, _time.GetUtcNow());
        return (await _bus.PublishAsync(message, ct).ConfigureAwait(false)).Accepted;
    }
}
