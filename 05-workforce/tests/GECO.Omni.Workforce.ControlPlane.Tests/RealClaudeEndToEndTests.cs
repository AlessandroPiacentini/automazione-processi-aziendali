using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using GECO.Omni.Workforce.ControlPlane;
using GECO.Omni.Workforce.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace GECO.Omni.Workforce.ControlPlane.Tests;

/// <summary>
/// Il percorso vero, senza finzioni sul lato agente: <c>claude</c> (Haiku, costa un po' di piano), l'hook <c>HookRelay</c> e <c>geco-bus</c> come
/// processi, il calendario finto come server MCP. Fanno finta solo Telegram (un finto server della Bot API) e il calendario. Non girano nella
/// pipeline (<c>Category=Integration</c>): <c>dotnet test tests/GECO.Omni.Workforce.ControlPlane.Tests --filter Category=Integration</c>.
/// </summary>
[Trait("Category", "Integration")]
[Collection("Claude vero: una sessione alla volta")]
public sealed class RealClaudeEndToEndTests(ITestOutputHelper output) : IAsyncLifetime
{
    private const long Ceo = 4242;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wf-real-" + Guid.NewGuid().ToString("N"));
    private FakeTelegram _tg = null!;
    private WebApplication _app = null!;
    private ControlPlaneParts _parts = null!;
    private string _calendarLog = null!;

    public async Task InitializeAsync()
    {
        _tg = await FakeTelegram.StartAsync();
        Directory.CreateDirectory(_dir);
        _calendarLog = Path.Combine(_dir, "calendar.log");

        var repo = RepoRoot();
        var configRoot = Path.Combine(_dir, "workforce");
        CopyDirectory(Path.Combine(repo, "workforce"), configRoot);
        foreach (var file in Directory.GetFiles(Path.Combine(configRoot, "agents"), "*.agent.yaml", SearchOption.AllDirectories))
        {
            var yaml = File.ReadAllText(file).Replace("modello: { default: sonnet }", "modello: { default: haiku }", StringComparison.Ordinal); // costo minimo
            // MAI il calendario vero in un test: al posto del connettore Google, il server finto (stessa mappa di permessi).
            yaml = yaml.Replace("mcp: [geco-bus]", "mcp: [geco-bus, geco-calendar]", StringComparison.Ordinal).Replace("connettori_claude_ai: [google-calendar]", "connettori_claude_ai: []", StringComparison.Ordinal);
            File.WriteAllText(file, yaml);
        }

        var configuration = Environment.GetEnvironmentVariable("GECO_TEST_CONFIGURATION") ?? InferConfiguration();
        var tools = Path.Combine(repo, "src", "GECO.Omni.Workforce.ControlPlane", "bin", configuration, "net10.0", "tools");
        var calendarDll = Path.Combine(repo, "tests", "GECO.Omni.Workforce.FakeCalendar", "bin", configuration, "net10.0", "GECO.Omni.Workforce.FakeCalendar.dll");
        Assert.True(File.Exists(calendarDll), "Costruire prima FakeCalendar: " + calendarDll);

        var settings = new WorkforceSettings
        {
            DataDirectory = Path.Combine(_dir, "data"),
            ConfigRoot = configRoot,
            Listen = $"http://127.0.0.1:{FreePort()}",
            HookRelayPath = Path.Combine(tools, "hookrelay", "GECO.Omni.Workforce.HookRelay.exe"),
            McpBusPath = Path.Combine(tools, "geco-bus", "GECO.Omni.Workforce.Mcp.Bus.dll"),
            Claude = new ClaudeSettings { Path = ClaudePath(), UseClassifier = false },
            UseScheduler = false, // prova del percorso senza Scheduler: nessun nodo registrato in questo test
            Telegram = new TelegramSettings { BotToken = FakeTelegram.Token, CeoUserId = Ceo, ApiBase = _tg.BaseAddress.AbsoluteUri },
            McpServers = new Dictionary<string, McpServerSettings>
            {
                ["geco-calendar"] = new() { Command = "dotnet", Args = [calendarDll], Env = new Dictionary<string, string> { ["FAKE_CALENDAR_LOG"] = _calendarLog } },
            },
        };
        _app = ControlPlaneApp.Build(settings, new ControlPlaneOverrides { DisableBackgroundLoops = true });
        _parts = _app.Services.GetRequiredService<ControlPlaneParts>();
        await _app.StartAsync();
    }

    public async Task DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
        await _tg.DisposeAsync();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { /* best effort */ }
    }

    [Fact]
    public async Task Il_ceo_sposta_un_appuntamento_con_approvazione_con_il_cli_vero()
    {
        // 1) il CEO scrive su Telegram
        _tg.SendText(Ceo, "@calendario Sposta l'evento e1 del calendario c1 (la call con Rossi) a domani 2026-11-18 alle 16:00: usa start 2026-11-18T16:00:00 e end 2026-11-18T17:00:00.");
        await _parts.Poller.PollOnceAsync(CancellationToken.None);
        Assert.Contains("Ho passato la richiesta a Assistente Calendario", _tg.Texts[^1], StringComparison.Ordinal);

        // 2) primo turno: l'agente legge, chiede l'approvazione e si ferma (nessuna modifica prima del ✅)
        await _parts.Runner.RunOnceAsync();
        await DumpAsync("dopo il turno 1");
        var calendarBefore = Calendar();
        Assert.DoesNotContain("calendar_update_event", calendarBefore, StringComparison.Ordinal);
        await _parts.Pump.PumpOnceAsync();
        var request = _tg.Messages.LastOrDefault(m => m["reply_markup"] is not null);
        Assert.NotNull(request);
        output.WriteLine("RICHIESTA AL CEO: " + request["text"]!.GetValue<string>());

        // 3) il CEO approva
        var approve = request["reply_markup"]!["inline_keyboard"]!.AsArray().SelectMany(r => r!.AsArray()).Select(b => b!["callback_data"]!.GetValue<string>()).Single(b => b.EndsWith(":y", StringComparison.Ordinal));
        _tg.Click(Ceo, approve, _tg.LastMessageId);
        await _parts.Poller.PollOnceAsync(CancellationToken.None);

        // 4) secondo turno: stessa sessione, esegue l'azione approvata e chiude
        await _parts.Runner.RunOnceAsync();
        await DumpAsync("dopo il turno 2");
        var calendarAfter = Calendar();
        Assert.Contains("calendar_update_event", calendarAfter, StringComparison.Ordinal);
        Assert.Contains("2026-11-18T16:00:00", calendarAfter, StringComparison.Ordinal);
        Assert.Equal(1, calendarAfter.Split('\n').Count(l => l.StartsWith("calendar_update_event", StringComparison.Ordinal))); // una volta sola

        await _parts.Pump.PumpOnceAsync();
        output.WriteLine("ULTIMO MESSAGGIO AL CEO: " + _tg.Texts[^1]);
        Assert.Contains(_tg.Texts, t => t.StartsWith("✅", StringComparison.Ordinal));
        Assert.True((await _parts.Audit.VerifyAsync("personale")).Intact);
    }

    // ───────────── supporto ─────────────

    private string Calendar() => File.Exists(_calendarLog) ? File.ReadAllText(_calendarLog) : string.Empty;

    private async Task DumpAsync(string label)
    {
        output.WriteLine($"── {label} ──");
        output.WriteLine("Calendario:\n" + Calendar());
        foreach (var e in (await _parts.Audit.GetRecentAsync("personale", 40)).Reverse())
            output.WriteLine($"{e.Event.Actor,-28} {e.Event.Type,-18} {e.Event.SubjectId,-48} {e.Event.Outcome}");
    }

    private static string InferConfiguration()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        return dir.Parent!.Name; // .../bin/<Configuration>/net10.0/
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "GECO.Omni.Workforce.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Radice del repository non trovata.");
    }

    private static string ClaudePath()
    {
        var fromEnv = Environment.GetEnvironmentVariable("GECO_CLAUDE_PATH");
        if (!string.IsNullOrWhiteSpace(fromEnv))
            return fromEnv;
        var local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin", OperatingSystem.IsWindows() ? "claude.exe" : "claude");
        return File.Exists(local) ? local : "claude";
    }

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(source))
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
        foreach (var dir in Directory.GetDirectories(source))
            CopyDirectory(dir, Path.Combine(target, Path.GetFileName(dir)));
    }
}
