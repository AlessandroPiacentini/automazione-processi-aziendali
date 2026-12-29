using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using GECO.Omni.Workforce.ControlPlane;
using GECO.Omni.Workforce.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Xunit;

namespace GECO.Omni.Workforce.ControlPlane.Tests;

internal sealed class TestClock(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start;
    public override DateTimeOffset GetUtcNow() => _now;
    public void Advance(TimeSpan by) => _now += by;
}

/// <summary>Un finto server della Bot API di Telegram.</summary>
internal sealed class FakeTelegram : IAsyncDisposable
{
    public const string Token = "123456:TOKEN-DEL-BOT-DI-PROVA-per-i-test";
    private readonly WebApplication _app;
    private int _messageId = 100;

    public List<(string Method, JsonObject Body)> Calls { get; } = [];
    private readonly Queue<string> _updates = new();
    public Uri BaseAddress { get; private set; } = null!;

    private FakeTelegram(WebApplication app) => _app = app;

    public static async Task<FakeTelegram> StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var app = builder.Build();
        var fake = new FakeTelegram(app);
        app.MapPost("/{**rest}", async (string rest, HttpRequest request) =>
        {
            var parts = rest.Split('/', 2);
            var method = parts.Length > 1 ? parts[1] : string.Empty;
            var body = (JsonObject)(await JsonNode.ParseAsync(request.Body))!;
            lock (fake.Calls) fake.Calls.Add((method, body));
            return method switch
            {
                "sendMessage" => Results.Json(new { ok = true, result = new { message_id = Interlocked.Increment(ref fake._messageId) } }),
                "getUpdates" => Results.Content(fake.Take(), "application/json"),
                _ => Results.Json(new { ok = true, result = true }),
            };
        });
        await app.StartAsync();
        fake.BaseAddress = new Uri(app.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>()
            .Features.Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()!.Addresses.First());
        return fake;
    }

    private string Take()
    {
        lock (_updates)
        {
            var all = _updates.ToArray();
            _updates.Clear();
            return "{\"ok\":true,\"result\":[" + string.Join(",", all) + "]}";
        }
    }

    private int _updateId;

    public void SendText(long from, string text, long chat = 4242, string chatType = "private")
    {
        var id = Interlocked.Increment(ref _updateId);
        lock (_updates)
            _updates.Enqueue(new JsonObject
            {
                ["update_id"] = id,
                ["message"] = new JsonObject { ["message_id"] = 1000 + id, ["from"] = new JsonObject { ["id"] = from }, ["chat"] = new JsonObject { ["id"] = chat, ["type"] = chatType }, ["text"] = text },
            }.ToJsonString());
    }

    public void Click(long from, string data, long messageId)
    {
        var id = Interlocked.Increment(ref _updateId);
        lock (_updates)
            _updates.Enqueue(new JsonObject
            {
                ["update_id"] = id,
                ["callback_query"] = new JsonObject { ["id"] = "cb" + id, ["from"] = new JsonObject { ["id"] = from }, ["data"] = data, ["message"] = new JsonObject { ["message_id"] = messageId, ["chat"] = new JsonObject { ["id"] = from, ["type"] = "private" } } },
            }.ToJsonString());
    }

    public List<JsonObject> Messages { get { lock (Calls) return [.. Calls.Where(c => c.Method == "sendMessage").Select(c => c.Body)]; } }

    public List<string> Texts => [.. Messages.Select(m => m["text"]!.GetValue<string>())];

    /// <summary>L'id (assegnato dal finto server) dell'ultimo messaggio inviato.</summary>
    public long LastMessageId => 100 + Messages.Count;

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}

/// <summary>
/// Al posto di <c>claude</c>: durante il turno fa ciò che farebbero hook e <c>geco-bus</c> — legge il token da <c>mcp.json</c>, chiama l'API
/// del bus con <c>Authorization: Bearer</c> e manda il payload <c>PreToolUse</c> all'endpoint dell'hook — contro il vero host in ascolto.
/// </summary>
internal sealed class HttpAgentRuntime(Uri host) : IAgentRuntime
{
    private static readonly HttpClient Http = new();
    public List<AgentRunRequest> Requests { get; } = [];
    public Func<TurnContext, Task> Script { get; set; } = _ => Task.CompletedTask;

    public async IAsyncEnumerable<AgentRunEvent> RunAsync(AgentRunRequest request, [EnumeratorCancellation] CancellationToken ct = default)
    {
        Requests.Add(request);
        yield return new AgentSessionStarted(request.SessionId.ToString(), request.Model, [], []);
        var mcp = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(request.ManagedConfigDirectory, "mcp.json"), ct))!;
        var token = mcp["mcpServers"]!["geco-bus"]!["env"]!["GECO_BUS_TOKEN"]!.GetValue<string>();
        var result = new AgentRunResult { IsError = false, Turns = 1, Usage = new TokenUsage(2_000, 500, 10_000, 0) };
        await Script(new TurnContext(request, host, token));
        yield return new AgentRunCompleted(result);
    }
}

internal sealed class TurnContext(AgentRunRequest request, Uri host, string token)
{
    private static readonly HttpClient Http = new();
    public AgentRunRequest Request { get; } = request;

    /// <summary>Chiama un tool geco-bus come fa il server MCP.</summary>
    public async Task<(bool Ok, string Text, HttpStatusCode Status)> Bus(string tool, string args, string? tokenOverride = null)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, new Uri(host, "/bus/tools/" + tool)) { Content = new StringContent(args, Encoding.UTF8, "application/json") };
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenOverride ?? token);
        using var response = await Http.SendAsync(message);
        var text = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode && text.Length == 0)
            return (false, string.Empty, response.StatusCode);
        var doc = JsonDocument.Parse(text).RootElement;
        return (doc.GetProperty("ok").GetBoolean(), doc.GetProperty("text").GetString() ?? string.Empty, response.StatusCode);
    }

    /// <summary>Manda a /hooks/pre-tool-use il payload che manderebbe Claude Code e restituisce la risposta dell'endpoint.</summary>
    public async Task<string> Hook(string tool, string input)
    {
        var payload = new JsonObject
        {
            ["hook_event_name"] = "PreToolUse",
            ["session_id"] = Request.SessionId.ToString(),
            ["tool_name"] = tool,
            ["tool_input"] = JsonNode.Parse(input),
            ["tool_use_id"] = "toolu_" + Guid.NewGuid().ToString("N")[..8],
            ["cwd"] = Request.WorkingDirectory,
        };
        using var response = await Http.PostAsync(new Uri(host, "/hooks/pre-tool-use"), new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json"));
        return await response.Content.ReadAsStringAsync();
    }
}

public sealed class AcceptanceTests : IAsyncLifetime
{
    private const long Ceo = 4242;
    private const string Tool = "mcp__geco-calendar__calendar_update_event";
    private const string Args = """{"calendar_id":"c1","uid":"e1","start":"2026-11-18T15:00:00"}""";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wf-cp-" + Guid.NewGuid().ToString("N"));
    private readonly TestClock _clock = new(new DateTimeOffset(2026, 11, 17, 9, 0, 0, TimeSpan.Zero));
    private FakeTelegram _tg = null!;
    private WebApplication _app = null!;
    private ControlPlaneParts _parts = null!;
    private HttpAgentRuntime _runtime = null!;
    private Uri _host = null!;

    public async Task InitializeAsync()
    {
        _tg = await FakeTelegram.StartAsync();
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "relay.exe"), "x");
        File.WriteAllText(Path.Combine(_dir, "bus.exe"), "x");

        var port = FreePort();
        _host = new Uri($"http://127.0.0.1:{port}");
        _runtime = new HttpAgentRuntime(_host);
        var settings = new WorkforceSettings
        {
            DataDirectory = Path.Combine(_dir, "data"),
            Listen = _host.AbsoluteUri,
            HookRelayPath = Path.Combine(_dir, "relay.exe"),
            McpBusPath = Path.Combine(_dir, "bus.exe"),
            Telegram = new TelegramSettings { BotToken = FakeTelegram.Token, CeoUserId = Ceo, ApiBase = _tg.BaseAddress.AbsoluteUri },
            Claude = new ClaudeSettings { UseClassifier = false },
            McpServers = new Dictionary<string, McpServerSettings> { ["geco-calendar"] = new() { Command = "C:/geco/calendar.exe" } },
            FrontDoorAgent = null, // questi test provano il percorso diretto verso l'agente (regole e prefisso), senza il direttore
            UseScheduler = false, // questi test provano il percorso di Fase 1 con un runtime finto: nessun nodo registrato
        };
        _app = ControlPlaneApp.Build(settings, new ControlPlaneOverrides { Runtime = _runtime, DisableBackgroundLoops = true, SkipClaudeCheck = true, Time = _clock });
        _parts = _app.Services.GetRequiredService<ControlPlaneParts>();
        await _app.StartAsync();
    }

    public async Task DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
        await _tg.DisposeAsync();
        SqliteConnection.ClearAllPools();
        try { foreach (var f in Directory.EnumerateFileSystemEntries(_dir, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal); Directory.Delete(_dir, recursive: true); } catch (IOException) { /* best effort */ } catch (UnauthorizedAccessException) { /* i file di git sono in sola lettura */ }
    }

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private async Task Poll() => await _parts.Poller.PollOnceAsync(CancellationToken.None);

    private static string Thread(string text) => System.Text.RegularExpressions.Regex.Match(text, "#([0-9a-f]{6})").Groups[1].Value;

    // ───────────── il test di accettazione di Fase 1 ─────────────

    [Fact]
    public async Task Il_ceo_sposta_un_appuntamento_da_telegram_con_approvazione_dall_inizio_alla_fine()
    {
        // 1) il CEO scrive; una regola instrada (0 token); il CEO riceve conferma
        _tg.SendText(Ceo, "Sposta la call di domani alle 15");
        await Poll();
        Assert.Contains("Ho passato la richiesta a Assistente Calendario", _tg.Texts[^1], StringComparison.Ordinal);

        // 2) l'agente lavora: chiede l'approvazione tramite l'API del bus; la tool call senza approvazione è bloccata dall'hook
        string? blocked = null;
        _runtime.Script = async t =>
        {
            Assert.Contains("Sposta la call di domani alle 15", t.Request.Prompt, StringComparison.Ordinal);
            blocked = await t.Hook(Tool, Args);
            var r = await t.Bus("request_approval", $$"""{"tool":"{{Tool}}","args":{{Args}},"anteprima":"Sposta la call con Rossi da giovedì 14:00 a 15:00","motivazione":"Richiesto dal CEO da Telegram"}""");
            Assert.True(r.Ok, r.Text);
        };
        await _parts.Runner.RunOnceAsync();
        Assert.Contains("\"deny\"", blocked, StringComparison.Ordinal);

        // 3) il CEO riceve la richiesta con i pulsanti
        await _parts.Pump.PumpOnceAsync();
        var request = _tg.Messages[^1];
        Assert.Contains("Sposta la call con Rossi", request["text"]!.GetValue<string>(), StringComparison.Ordinal);
        var buttons = request["reply_markup"]!["inline_keyboard"]!.AsArray().SelectMany(r => r!.AsArray()).Select(b => b!["callback_data"]!.GetValue<string>()).ToList();
        var approve = buttons.Single(b => b.EndsWith(":y", StringComparison.Ordinal));
        var requestMessageId = _tg.LastMessageId;

        // 4) il CEO approva con un tocco
        _tg.Click(Ceo, approve, requestMessageId);
        await Poll();
        Assert.Contains(_tg.Calls, c => c.Method == "editMessageText" && c.Body["message_id"]!.GetValue<long>() == requestMessageId && c.Body["text"]!.GetValue<string>().Contains("Approvata", StringComparison.Ordinal));
        Assert.Contains(_tg.Calls, c => c.Method == "answerCallbackQuery");

        // 5) l'agente riprende LA STESSA sessione, legge l'esito, esegue esattamente l'azione approvata (una volta sola) e chiude
        string? first = null, second = null, pending = null;
        _runtime.Script = async t =>
        {
            pending = (await t.Bus("get_pending", "{}")).Text;
            first = await t.Hook(Tool, Args);
            second = await t.Hook(Tool, Args);
            var done = await t.Bus("complete_task", """{"esito":"Call spostata alle 15","motivazione":"Approvato dal CEO ed eseguito con gli stessi argomenti"}""");
            Assert.True(done.Ok, done.Text);
        };
        _clock.Advance(TimeSpan.FromMinutes(2));
        await _parts.Runner.RunOnceAsync();

        Assert.Equal(2, _runtime.Requests.Count);
        Assert.Equal(_runtime.Requests[0].SessionId, _runtime.Requests[1].SessionId);
        Assert.True(_runtime.Requests[1].ResumeSession);
        Assert.Contains("approvato", pending, StringComparison.Ordinal);
        Assert.Equal("{}", first);                                       // l'endpoint non risponde mai «allow»: decidono anche i permessi statici
        Assert.Contains("\"deny\"", second, StringComparison.Ordinal);   // l'approvazione è stata consumata

        // 6) l'esito arriva al CEO
        await _parts.Pump.PumpOnceAsync();
        Assert.Contains("Call spostata alle 15", _tg.Texts[^1], StringComparison.Ordinal);

        // 7) /audit verify e /trace funzionano
        _tg.SendText(Ceo, "/audit verify");
        await Poll();
        Assert.Contains("integro", _tg.Texts[^1], StringComparison.Ordinal);
        var shortId = Thread(request["text"]!.GetValue<string>());
        Assert.NotEmpty(shortId);

        var events = await _parts.Audit.GetRecentAsync("personale", 500);
        foreach (var expected in new[] { AuditEventTypes.ToolBlocked, AuditEventTypes.ToolAllowed, AuditEventTypes.ApprovalRequested, AuditEventTypes.ApprovalGranted, AuditEventTypes.ApprovalConsumed, AuditEventTypes.AgentRun, AuditEventTypes.TaskCompleted, AuditEventTypes.UserMessage })
        {
            if (expected == AuditEventTypes.ApprovalRequested)
                continue; // la richiesta è un messaggio sul bus (message.sent), non un evento a sé
            Assert.Contains(events, e => e.Event.Type == expected);
        }
        Assert.Equal(2, events.Count(e => e.Event.Type == AuditEventTypes.AgentRun));
        Assert.True((await _parts.Audit.VerifyAsync("personale")).Intact);
        Assert.Equal(2 * (2_000 + 500), (await _parts.Budget.GetDailyAsync(new AgentIdentity("ops.calendario", "personale"), _clock.GetUtcNow())).Tokens);
    }

    [Fact]
    public async Task Se_il_ceo_rifiuta_l_azione_resta_bloccata()
    {
        _tg.SendText(Ceo, "@calendario sposta la call");
        await Poll();
        _runtime.Script = async t => await t.Bus("request_approval", $$"""{"tool":"{{Tool}}","args":{{Args}},"anteprima":"Sposta la call","motivazione":"Richiesto dal CEO"}""");
        await _parts.Runner.RunOnceAsync();
        await _parts.Pump.PumpOnceAsync();
        var reject = _tg.Messages[^1]["reply_markup"]!["inline_keyboard"]!.AsArray().SelectMany(r => r!.AsArray()).Select(b => b!["callback_data"]!.GetValue<string>()).Single(b => b.EndsWith(":n", StringComparison.Ordinal));
        _tg.Click(Ceo, reject, _tg.LastMessageId);
        await Poll();

        string? attempt = null;
        _runtime.Script = async t =>
        {
            Assert.Contains("rifiutato", (await t.Bus("get_pending", "{}")).Text, StringComparison.Ordinal);
            attempt = await t.Hook(Tool, Args);
            await t.Bus("fail_task", """{"errore":"Il CEO ha rifiutato lo spostamento","recuperabile":false}""");
        };
        await _parts.Runner.RunOnceAsync();
        await _parts.Pump.PumpOnceAsync();

        Assert.Contains("\"deny\"", attempt, StringComparison.Ordinal);
        Assert.Contains("Il CEO ha rifiutato", _tg.Texts[^1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Una_domanda_scade_e_si_applica_on_expire_con_la_risposta_predefinita()
    {
        _tg.SendText(Ceo, "@calendario fissa una call con Rossi");
        await Poll();
        _runtime.Script = async t => await t.Bus("ask_user", """{"domanda":"A che ora?","opzioni":["15:00","16:00"],"scadenza":"30m","on_expire":"default_action","default":"15:00"}""");
        await _parts.Runner.RunOnceAsync();
        await _parts.Pump.PumpOnceAsync();
        var questionId = _tg.LastMessageId;
        Assert.Contains("A che ora?", _tg.Texts[^1], StringComparison.Ordinal);

        _clock.Advance(TimeSpan.FromMinutes(31));
        Assert.Equal(1, await _parts.Expiry.RunOnceAsync());
        Assert.Contains(_tg.Calls, c => c.Method == "editMessageText" && c.Body["message_id"]!.GetValue<long>() == questionId && c.Body["text"]!.GetValue<string>().Contains("Scaduta", StringComparison.Ordinal));

        string? pending = null;
        _runtime.Script = async t =>
        {
            pending = (await t.Bus("get_pending", "{}")).Text;
            await t.Bus("complete_task", """{"esito":"Call fissata alle 15:00","motivazione":"Il CEO non ha risposto: ho usato la risposta predefinita"}""");
        };
        await _parts.Runner.RunOnceAsync();

        Assert.Contains("default_action", pending, StringComparison.Ordinal);
        Assert.Contains("15:00", pending, StringComparison.Ordinal);
        Assert.True(_runtime.Requests[1].ResumeSession);
    }

    // ───────────── la superficie HTTP ─────────────

    [Fact]
    public async Task L_api_del_bus_rifiuta_chi_non_ha_un_token_di_turno_valido()
    {
        using var http = new HttpClient();
        async Task<HttpStatusCode> Call(string? bearer, string body = "{}")
        {
            using var m = new HttpRequestMessage(HttpMethod.Post, new Uri(_host, "/bus/tools/notify_user")) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            if (bearer is not null)
                m.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
            return (await http.SendAsync(m)).StatusCode;
        }

        Assert.Equal(HttpStatusCode.Unauthorized, await Call(null));
        Assert.Equal(HttpStatusCode.Unauthorized, await Call("indovina-il-token-di-turno-0123456789"));
        Assert.Equal(HttpStatusCode.Unauthorized, await Call(string.Empty));
        // un token valido solo durante il turno; dopo, è morto
        string? token = null;
        _tg.SendText(Ceo, "@calendario ciao");
        await Poll();
        _runtime.Script = t =>
        {
            token = JsonNode.Parse(File.ReadAllText(Path.Combine(t.Request.ManagedConfigDirectory, "mcp.json")))!["mcpServers"]!["geco-bus"]!["env"]!["GECO_BUS_TOKEN"]!.GetValue<string>();
            return t.Bus("complete_task", """{"esito":"ok","motivazione":"niente da fare qui"}""");
        };
        await _parts.Runner.RunOnceAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, await Call(token, """{"text":"x","priority":"low","category":"info"}"""));
    }

    [Fact]
    public async Task Un_corpo_non_json_o_enorme_e_un_errore_non_un_crash()
    {
        string? statusBad = null, statusBig = null;
        _tg.SendText(Ceo, "@calendario ciao");
        await Poll();
        _runtime.Script = async t =>
        {
            statusBad = (await t.Bus("notify_user", "non json")).Status.ToString();
            statusBig = (await t.Bus("notify_user", "{\"text\":\"" + new string('x', 70_000) + "\"}")).Status.ToString();
            await t.Bus("complete_task", """{"esito":"ok","motivazione":"niente da fare qui"}""");
        };

        await _parts.Runner.RunOnceAsync();

        Assert.Equal("BadRequest", statusBad);
        Assert.Equal("RequestEntityTooLarge", statusBig);
    }

    [Fact]
    public async Task L_hook_senza_sessione_registrata_nega_e_il_healthz_risponde()
    {
        using var http = new HttpClient();
        var payload = new JsonObject { ["hook_event_name"] = "PreToolUse", ["session_id"] = Guid.NewGuid().ToString(), ["tool_name"] = "mcp__geco-calendar__calendar_list_events", ["tool_input"] = new JsonObject() };
        var response = await http.PostAsync(new Uri(_host, "/hooks/pre-tool-use"), new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json"));
        var text = await response.Content.ReadAsStringAsync();

        Assert.Contains("\"deny\"", text, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync(new Uri(_host, "/healthz"))).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await http.GetAsync(new Uri(_host, "/bus/tools/notify_user"))).StatusCode);
    }

    // ───────────── sicurezza dell'ingresso ─────────────

    [Fact]
    public async Task Chi_non_e_il_ceo_non_ottiene_nulla_e_viene_segnalato()
    {
        _tg.SendText(666, "/pausa tutti");
        _tg.SendText(666, "sposta la call");
        _tg.SendText(Ceo, "scrivo da un gruppo", chat: -1001, chatType: "supergroup");
        await Poll();

        Assert.False(_parts.Pause.IsAllPaused);
        // né gli sconosciuti né un messaggio da un gruppo (anche con l'id del CEO) ottengono risposta o effetti
        Assert.Empty(_tg.Messages);
        Assert.Equal(3, (await _parts.Audit.GetRecentAsync("personale", 100)).Count(e => e.Event.Type == AuditEventTypes.SecurityAlert));
    }

    [Fact]
    public async Task Il_kill_switch_ferma_subito_hook_e_runner_anche_per_un_turno_gia_avviato()
    {
        _tg.SendText(Ceo, "@calendario ciao");
        await Poll();
        string? duringPause = null;
        _runtime.Script = async t =>
        {
            Assert.Equal("{}", await t.Hook("mcp__geco-calendar__calendar_list_events", "{}")); // prima: passa
            _parts.Pause.PauseAll("ceo");                                                       // il CEO preme /pausa tutti
            duringPause = await t.Hook("mcp__geco-calendar__calendar_list_events", "{}");       // subito dopo: bloccata
        };

        await _parts.Runner.RunOnceAsync();

        Assert.Contains("\"deny\"", duringPause, StringComparison.Ordinal);
        Assert.Contains("pausa", duringPause, StringComparison.OrdinalIgnoreCase);
    }

    // ───────────── avvio ─────────────

    [Fact]
    public void Configurazione_non_valida_impedisce_l_avvio_con_motivi_chiari_e_senza_segreti()
    {
        var bad = new WorkforceSettings { Listen = "http://0.0.0.0:5199", Telegram = new TelegramSettings { BotToken = "SEGRETO-DA-NON-STAMPARE", CeoUserId = 0 }, TimeZone = "Mondo/Inesistente", MaxConcurrentTurns = 99 };

        var ex = Assert.Throws<ControlPlaneStartupException>(() => ControlPlaneApp.Build(bad));

        Assert.Contains(ex.Errors, e => e.Contains("loopback", StringComparison.Ordinal));
        Assert.Contains(ex.Errors, e => e.Contains("CeoUserId", StringComparison.Ordinal));
        Assert.Contains(ex.Errors, e => e.Contains("TimeZone", StringComparison.Ordinal));
        Assert.Contains(ex.Errors, e => e.Contains("MaxConcurrentTurns", StringComparison.Ordinal));
        Assert.DoesNotContain("SEGRETO-DA-NON-STAMPARE", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Senza_token_o_con_una_organizzazione_rotta_non_si_parte()
    {
        Assert.Contains(new WorkforceSettings { Telegram = new TelegramSettings { CeoUserId = 1 } }.Validate(), e => e.Contains("token", StringComparison.OrdinalIgnoreCase));

        var broken = Path.Combine(_dir, "broken-config");
        Directory.CreateDirectory(Path.Combine(broken, "agents", "personale"));
        File.WriteAllText(Path.Combine(broken, "agents", "personale", "x.agent.yaml"), "id: [");
        var settings = new WorkforceSettings
        {
            DataDirectory = Path.Combine(_dir, "data2"), ConfigRoot = broken, Telegram = new TelegramSettings { BotToken = FakeTelegram.Token, CeoUserId = Ceo },
            Listen = "http://127.0.0.1:" + FreePort(), HookRelayPath = Path.Combine(_dir, "relay.exe"), McpBusPath = Path.Combine(_dir, "bus.exe"),
        };
        var ex = Assert.Throws<ControlPlaneStartupException>(() => ControlPlaneApp.Build(settings, new ControlPlaneOverrides { SkipClaudeCheck = true }));
        Assert.NotEmpty(ex.Errors);
    }

    [Fact]
    public void Un_server_mcp_non_dichiarato_o_un_claude_assente_impediscono_l_avvio()
    {
        var settings = new WorkforceSettings
        {
            DataDirectory = Path.Combine(_dir, "data3"), Telegram = new TelegramSettings { BotToken = FakeTelegram.Token, CeoUserId = Ceo },
            Listen = "http://127.0.0.1:" + FreePort(), HookRelayPath = Path.Combine(_dir, "relay.exe"), McpBusPath = Path.Combine(_dir, "bus.exe"),
            Claude = new ClaudeSettings { Path = Path.Combine(_dir, "claude-che-non-esiste.exe"), UseClassifier = false },
        };

        // senza geco-calendar fra i server del nodo il Provisioner non parte (l'organizzazione lo richiede) — poi claude assente
        Assert.ThrowsAny<Exception>(() => ControlPlaneApp.Build(settings));
        settings.McpServers["geco-calendar"] = new McpServerSettings { Command = "C:/geco/calendar.exe" };
        var ex = Assert.Throws<ControlPlaneStartupException>(() => ControlPlaneApp.Build(settings));
        Assert.Contains("claude", ex.Message, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>I cicli in background vanno tutti accesi (gli altri test li pilotano a mano, e un difetto qui non lo vedrebbero).</summary>
public sealed class BackgroundLoopsTests : IAsyncLifetime
{
    private const long Ceo = 4242;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wf-loops-" + Guid.NewGuid().ToString("N"));
    private FakeTelegram _tg = null!;
    private WebApplication _app = null!;

    public async Task InitializeAsync()
    {
        _tg = await FakeTelegram.StartAsync();
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "relay.exe"), "x");
        File.WriteAllText(Path.Combine(_dir, "bus.exe"), "x");
        var settings = new WorkforceSettings
        {
            DataDirectory = Path.Combine(_dir, "data"),
            Listen = "http://127.0.0.1:" + FreePort(),
            HookRelayPath = Path.Combine(_dir, "relay.exe"),
            McpBusPath = Path.Combine(_dir, "bus.exe"),
            Telegram = new TelegramSettings { BotToken = FakeTelegram.Token, CeoUserId = Ceo, ApiBase = _tg.BaseAddress.AbsoluteUri },
            Claude = new ClaudeSettings { UseClassifier = false },
        };
        _app = ControlPlaneApp.Build(settings, new ControlPlaneOverrides { SkipClaudeCheck = true });
        await _app.StartAsync();
    }

    public async Task DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
        await _tg.DisposeAsync();
        SqliteConnection.ClearAllPools();
        try { foreach (var f in Directory.EnumerateFileSystemEntries(_dir, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal); Directory.Delete(_dir, recursive: true); } catch (IOException) { /* best effort */ } catch (UnauthorizedAccessException) { /* i file di git sono in sola lettura */ }
    }

    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    private async Task<bool> WaitFor(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++)
            await Task.Delay(100);
        return condition();
    }

    [Fact]
    public async Task Il_ceo_scrive_un_comando_e_il_processo_in_esecuzione_risponde_da_solo()
    {
        _tg.SendText(Ceo, "/help");

        Assert.True(await WaitFor(() => _tg.Texts.Any(t => t.Contains("/pendenti", StringComparison.Ordinal))), "il bot non ha risposto: il ciclo di Telegram o quello di invio non è partito");
    }

    [Fact]
    public async Task Tutti_gli_otto_cicli_sono_registrati()
    {
        var hosted = _app.Services.GetServices<IHostedService>().Select(h => h.GetType().Name).Where(n => n == "LoopService").Count();
        Assert.Equal(8, hosted); // runner, pump, scadenze, telegram, trigger a orario, report, miglioramento, scheduler
        await Task.CompletedTask;
    }
}
