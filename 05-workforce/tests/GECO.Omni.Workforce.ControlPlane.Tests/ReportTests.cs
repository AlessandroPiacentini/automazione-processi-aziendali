using System.Net;
using System.Net.Sockets;
using GECO.Omni.Workforce.ControlPlane;
using GECO.Omni.Workforce.Orchestration;
using GECO.Omni.Workforce.Registry;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace GECO.Omni.Workforce.ControlPlane.Tests;

/// <summary>Acceptance di Fase 3: il riepilogo del CEO arriva ogni giorno (e ogni settimana) dall'audit, senza token, una volta sola.</summary>
public sealed class ReportTests : IAsyncLifetime
{
    private static readonly TimeZoneInfo Zurich = TimeZoneInfo.FindSystemTimeZoneById("Europe/Zurich");
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wf-rep-" + Guid.NewGuid().ToString("N"));
    private readonly TestClock _clock = new(Utc(2026, 11, 17, 8, 0));
    private FakeTelegram _tg = null!;
    private WebApplication _app = null!;
    private ControlPlaneParts _parts = null!;

    private static DateTimeOffset Utc(int y, int mo, int d, int h, int mi) =>
        new(TimeZoneInfo.ConvertTimeToUtc(new DateTime(y, mo, d, h, mi, 0, DateTimeKind.Unspecified), Zurich), TimeSpan.Zero);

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

    private async Task<IReadOnlyList<BusMessage>> ToUser() => await _parts.Bus.LeaseAsync(AddressKind.User, 50, TimeSpan.FromMinutes(1));

    private async Task AuditAsync(string type, string actor, string subject, string kind = "task", TokenUsage? usage = null, string outcome = "ok") =>
        await _parts.Audit.AppendAsync(new WorkforceAuditEvent("personale", actor, type, kind, subject, Usage: usage, Outcome: outcome));

    [Fact]
    public async Task Alle_20_arriva_il_riepilogo_del_giorno_con_cio_che_e_successo_e_una_sola_volta()
    {
        await AuditAsync(AuditEventTypes.TaskCompleted, "agent:ops.calendario", "t1");
        await AuditAsync(AuditEventTypes.TaskCompleted, "agent:ops.calendario", "t2");
        await AuditAsync(AuditEventTypes.TaskFailed, "agent:ops.dev", "t3");
        await AuditAsync(AuditEventTypes.AgentRun, "agent:ops.calendario", "t1", usage: new TokenUsage(30_000, 4_000, 0, 6_000));
        await AuditAsync(AuditEventTypes.ApprovalRequested, "agent:ops.calendario", "a1", "approval");
        await AuditAsync(AuditEventTypes.ToolBlocked, "agent:ops.dev", "Bash", "tool");

        _clock.Advance(Utc(2026, 11, 17, 19, 59) - _clock.GetUtcNow());
        await _parts.Reports!.RunOnceAsync();
        Assert.Empty(await ToUser()); // prima delle 20 non arriva

        _clock.Advance(TimeSpan.FromMinutes(1)); // 20:00 a Zurigo
        Assert.Equal(["daily"], await _parts.Reports.RunOnceAsync());
        var message = Assert.Single(await ToUser());
        Assert.Equal(MessageType.Notify, message.Type);
        var text = message.Payload.GetProperty("testo").GetString()!;
        Assert.Contains("Riepilogo del 17/11/2026", text, StringComparison.Ordinal);
        Assert.Contains("2 completati", text, StringComparison.Ordinal);
        Assert.Contains("1 falliti", text, StringComparison.Ordinal);
        Assert.Contains("ops.calendario: 2", text, StringComparison.Ordinal);
        Assert.Contains("40k", text, StringComparison.Ordinal);   // 30k + 4k + 6k token
        Assert.Contains("1 richieste", text, StringComparison.Ordinal);
        Assert.Contains("bloccate", text, StringComparison.Ordinal);

        // un secondo giro nella stessa finestra non lo rimanda (id deterministico)
        _clock.Advance(TimeSpan.FromSeconds(20));
        await _parts.Reports.RunOnceAsync();
        Assert.Empty(await ToUser()); // niente di nuovo in coda: il bus deduplica per id
    }

    [Fact]
    public async Task Un_giorno_senza_attivita_lo_dice_e_un_pc_acceso_in_ritardo_recupera_il_riepilogo_ma_non_oltre_la_tolleranza()
    {
        _clock.Advance(Utc(2026, 11, 17, 22, 0) - _clock.GetUtcNow()); // PC acceso alle 22: il riepilogo delle 20 era mancato
        Assert.Equal(["daily"], await _parts.Reports!.RunOnceAsync());
        Assert.Contains("Nessuna attività", Assert.Single(await ToUser()).Payload.GetProperty("testo").GetString(), StringComparison.Ordinal);

        _clock.Advance(Utc(2026, 11, 18, 3, 0) - _clock.GetUtcNow()); // oltre le 6 ore di tolleranza di ieri e prima delle 20 di oggi
        Assert.Empty(await _parts.Reports.RunOnceAsync());
    }

    [Fact]
    public async Task La_domenica_alle_18_arriva_il_riepilogo_settimanale_con_il_confronto()
    {
        // domenica 22/11/2026: la settimana è 15/11 18:00 → 22/11 18:00
        await AuditAsync(AuditEventTypes.TaskCompleted, "agent:ops.calendario", "t1");
        _clock.Advance(Utc(2026, 11, 22, 18, 0) - _clock.GetUtcNow());

        var sent = await _parts.Reports!.RunOnceAsync();

        Assert.Contains("weekly", sent);
        var weekly = (await ToUser()).Single(m => m.Id.StartsWith("report_weekly_", StringComparison.Ordinal));
        Assert.Contains("settimana", weekly.Payload.GetProperty("testo").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Il_riepilogo_mostra_assunzioni_e_cambi_di_stato_e_gli_allarmi_di_sicurezza()
    {
        await AuditAsync("org.hired", "ceo", "ops.report", "agent");
        await AuditAsync(AuditEventTypes.AgentStateChanged, "ceo", "ops.report", "agent");
        await AuditAsync(AuditEventTypes.SecurityAlert, "system:gateway", "inbound", "channel", outcome: "blocked");
        _clock.Advance(Utc(2026, 11, 17, 20, 0) - _clock.GetUtcNow());

        await _parts.Reports!.RunOnceAsync();

        var text = Assert.Single(await ToUser()).Payload.GetProperty("testo").GetString()!;
        Assert.Contains("Assunto ops.report", text, StringComparison.Ordinal);
        Assert.Contains("cambio di stato", text, StringComparison.Ordinal);
        Assert.Contains("Allarmi di sicurezza: 1", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Ogni_reparto_riceve_il_proprio_riepilogo_con_i_work_item_e_la_domenica_il_documento_settimanale()
    {
        var repo = Path.Combine(_dir, "repo");
        Directory.CreateDirectory(Path.Combine(repo, ".git"));
        var created = await _parts.Lifecycle.CreateDepartmentAsync(new DepartmentParameters("geco-omni", "GECO Omni", TenantKind.Internal, TenantIsolation.None, "C#",
            new RepositoryDefinition("omni", repo, "main", "git --version"), "", 1, 1_000_000, 0), LifecycleActor.Ceo);
        Assert.True(created.Ok, created.Message);

        // un reparto appena creato non riceve riepiloghi
        _clock.Advance(Utc(2026, 11, 17, 20, 0) - _clock.GetUtcNow());
        await _parts.Reports!.RunOnceAsync();
        Assert.DoesNotContain(await ToUser(), m => m.Tenant == "geco-omni");

        Assert.True((await _parts.Lifecycle.SetTenantStatusAsync("geco-omni", TenantStatus.Onboarding, LifecycleActor.Ceo)).Ok);
        await _parts.Audit.AppendAsync(new WorkforceAuditEvent("geco-omni", "agent:gecoomni.pm", "work.opened", "work", "wi-00000001"));
        await _parts.Audit.AppendAsync(new WorkforceAuditEvent("geco-omni", "agent:gecoomni.testrunner", "work.verified", "work", "wi-00000001", Data: System.Text.Json.JsonSerializer.SerializeToElement(new { build = true, test_rossi = 2 })));
        await _parts.Audit.AppendAsync(new WorkforceAuditEvent("geco-omni", "agent:gecoomni.pm", "work.merged", "work", "wi-00000001"));

        _clock.Advance(Utc(2026, 11, 22, 18, 0) - _clock.GetUtcNow()); // domenica 18:00: giornaliero (20:00 di ieri è passato) e settimanale
        var sent = await _parts.Reports.RunOnceAsync();

        Assert.Contains("weekly:geco-omni", sent);
        var weekly = (await ToUser()).Single(m => m.Id.StartsWith("report_weekly_geco-omni_", StringComparison.Ordinal));
        var text = weekly.Payload.GetProperty("testo").GetString()!;
        Assert.Equal("geco-omni", weekly.Tenant);
        Assert.Contains("1 uniti", text, StringComparison.Ordinal);
        Assert.Contains("1 con problemi", text, StringComparison.Ordinal);
        var file = Directory.GetFiles(Path.Combine(_dir, "cp", "reports", "geco-omni"), "settimana-*.md").Single();
        var document = File.ReadAllText(file);
        Assert.Contains("## Avanzamento", document, StringComparison.Ordinal);
        Assert.Contains("Work item uniti (velocity): 1", document, StringComparison.Ordinal);
        Assert.DoesNotContain("personale", document, StringComparison.Ordinal);   // nessun dato di un altro tenant
    }
}
