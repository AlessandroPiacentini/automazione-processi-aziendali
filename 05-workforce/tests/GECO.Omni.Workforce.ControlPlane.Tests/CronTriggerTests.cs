using System.Net;
using System.Net.Sockets;
using GECO.Omni.Workforce.ControlPlane;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace GECO.Omni.Workforce.ControlPlane.Tests;

/// <summary>Il briefing delle 7:00 di <c>ops.calendario</c> (e ogni altro trigger a orario) nel control plane vero.</summary>
public sealed class CronTriggerTests : IAsyncLifetime
{
    private static readonly TimeZoneInfo Zurich = TimeZoneInfo.FindSystemTimeZoneById("Europe/Zurich");
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wf-cron-" + Guid.NewGuid().ToString("N"));
    private readonly TestClock _clock = new(Utc(2026, 11, 17, 6, 59));
    private FakeTelegram _tg = null!;
    private WebApplication _app = null!;
    private ControlPlaneParts _parts = null!;

    private static DateTimeOffset Utc(int y, int mo, int d, int h, int mi) =>
        new(TimeZoneInfo.ConvertTimeToUtc(new DateTime(y, mo, d, h, mi, 0, DateTimeKind.Unspecified), Zurich), TimeSpan.Zero); // ora di Zurigo

    public async Task InitializeAsync()
    {
        _tg = await FakeTelegram.StartAsync();
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "relay.exe"), "x");
        File.WriteAllText(Path.Combine(_dir, "bus.exe"), "x");
        int port;
        using (var l = new TcpListener(IPAddress.Loopback, 0)) { l.Start(); port = ((IPEndPoint)l.LocalEndpoint).Port; }
        var settings = new WorkforceSettings
        {
            DataDirectory = Path.Combine(_dir, "cp"),
            Listen = $"http://127.0.0.1:{port}",
            TimeZone = "Europe/Zurich",
            HookRelayPath = Path.Combine(_dir, "relay.exe"),
            McpBusPath = Path.Combine(_dir, "bus.exe"),
            Telegram = new TelegramSettings { BotToken = FakeTelegram.Token, CeoUserId = 1, ApiBase = _tg.BaseAddress.AbsoluteUri },
            Claude = new ClaudeSettings { UseClassifier = false },
            McpServers = new Dictionary<string, McpServerSettings> { ["geco-calendar"] = new() { Command = "C:/geco/calendar.exe" } },
        };
        _app = ControlPlaneApp.Build(settings, new ControlPlaneOverrides { DisableBackgroundLoops = true, SkipClaudeCheck = true, Time = _clock });
        _parts = _app.Services.GetRequiredService<ControlPlaneParts>();
        await _app.StartAsync();
    }

    public async Task DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
        await _tg.DisposeAsync();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private async Task<IReadOnlyList<BusMessage>> Pending() => await _parts.Bus.LeaseAsync(AddressKind.Agent, 50, TimeSpan.FromMinutes(1));

    [Fact]
    public async Task Prima_delle_7_non_scatta_nulla_alle_7_parte_il_briefing_a_nome_del_ceo()
    {
        Assert.Empty(await _parts.Triggers.RunOnceAsync());
        Assert.Empty(await Pending());

        _clock.Advance(TimeSpan.FromMinutes(2)); // 07:01 a Zurigo
        var proposed = await _parts.Triggers.RunOnceAsync();

        Assert.Equal(["cron_ops.calendario_202611170600"], proposed); // l'id è in UTC: le 07:00 di Zurigo sono le 06:00 UTC
        var task = Assert.Single(await Pending());
        Assert.Equal(BusAddress.User, task.From);                    // l'esito torna al CEO
        Assert.Equal(BusAddress.Agent("ops.calendario"), task.To);
        Assert.Equal(MessageType.Task, task.Type);
        Assert.Contains("Briefing del mattino", task.Payload.GetProperty("testo").GetString(), StringComparison.Ordinal);
        Assert.Equal("trigger a orario", task.Payload.GetProperty("origine").GetString());
    }

    [Fact]
    public async Task Piu_giri_e_un_riavvio_non_duplicano_il_briefing()
    {
        _clock.Advance(TimeSpan.FromMinutes(2));
        await _parts.Triggers.RunOnceAsync();
        await _parts.Triggers.RunOnceAsync();
        await _parts.Triggers.RunOnceAsync();
        _clock.Advance(TimeSpan.FromMinutes(5));
        await _parts.Triggers.RunOnceAsync();

        Assert.Single(await Pending());
        Assert.NotNull(_parts.Triggers.LastRun);
    }

    [Fact]
    public async Task Un_control_plane_acceso_in_ritardo_recupera_il_briefing_entro_due_ore_e_non_oltre()
    {
        _clock.Advance(TimeSpan.FromMinutes(90)); // 08:29: era spento alle 7
        Assert.Single(await _parts.Triggers.RunOnceAsync());

        var late = Utc(2026, 11, 17, 15, 0);       // 15:00: il briefing del mattino non serve più
        _clock.Advance(late - _clock.GetUtcNow());
        Assert.Empty(await _parts.Triggers.RunOnceAsync());
    }

    [Fact]
    public async Task Il_giorno_dopo_scatta_di_nuovo_con_un_altro_id()
    {
        _clock.Advance(TimeSpan.FromMinutes(2));
        await _parts.Triggers.RunOnceAsync();
        _clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(["cron_ops.calendario_202611180600"], await _parts.Triggers.RunOnceAsync());
        Assert.Equal(2, (await Pending()).Count);
    }

    [Fact]
    public void Un_manifest_con_un_orario_non_valido_o_senza_compito_e_rifiutato_al_caricamento()
    {
        const string valid = "apiVersion: workforce.geco/v1\nkind: Agent\nid: ops.prova\ntenant: personale\nnome: \"Prova\"\nlivello: operativo\nriporta_a: mgr.operations\nmansione: >\n  Una mansione abbastanza lunga per superare il minimo dello schema.\nmodello: { default: haiku }\nruntime: { modo: task, max_turni_per_task: 5, timeout_task: 5m }\ntrigger:\n  - ##TRIGGER##\ntool: { mcp: [geco-bus], browser: false, web_search: false, bash: false }\npermessi: { consentiti: [], approvazione: [], vietati: [\"*\"] }\nbudget: { token_giorno: 1000, priorita: normale }\nstato: bozza\n";
        string With(string trigger) => valid.Replace("##TRIGGER##", trigger, StringComparison.Ordinal);

        Assert.True(Registry.AgentManifestParser.Parse(With("{ cron: \"0 7 * * *\", compito: \"Fai il briefing del mattino\" }")).IsValid);
        Assert.Contains(Registry.AgentManifestParser.Parse(With("{ cron: \"0 7 * *\", compito: \"Fai il briefing del mattino\" }")).Errors, e => e.Contains("cron non valido", StringComparison.Ordinal));
        Assert.False(Registry.AgentManifestParser.Parse(With("{ cron: \"0 7 * * *\" }")).IsValid); // senza compito
    }
}
