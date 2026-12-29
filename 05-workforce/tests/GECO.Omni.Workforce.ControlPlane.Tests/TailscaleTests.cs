using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using GECO.Omni.Workforce.ControlPlane;
using GECO.Omni.Workforce.Domain;
using GECO.Omni.Workforce.NodeAgent;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace GECO.Omni.Workforce.ControlPlane.Tests;

/// <summary>
/// Il control plane sulla VERA interfaccia Tailscale di questa macchina (ADR-015): ascolta su loopback e su 100.x, e dalla tailnet nega ciò che da loopback si accetta sulla fiducia.
/// Senza Tailscale attivo su questa macchina i test non hanno nulla da provare e terminano subito.
/// </summary>
public sealed class TailscaleTests(ITestOutputHelper output) : IAsyncLifetime
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wf-ts-" + Guid.NewGuid().ToString("N"));
    private readonly IPAddress? _tailnet = TailnetAddress.FindLocal();
    private FakeTelegram _tg = null!;
    private WebApplication? _app;
    private ControlPlaneParts _parts = null!;
    private Uri _loopback = null!;
    private Uri _tailnetUri = null!;

    public async Task InitializeAsync()
    {
        _tg = await FakeTelegram.StartAsync();
        Directory.CreateDirectory(_dir);
        if (_tailnet is null)
        {
            output.WriteLine("Tailscale non attivo su questa macchina: prove saltate.");
            return;
        }
        File.WriteAllText(Path.Combine(_dir, "relay.exe"), "x");
        File.WriteAllText(Path.Combine(_dir, "bus.exe"), "x");
        int port;
        using (var l = new TcpListener(IPAddress.Loopback, 0)) { l.Start(); port = ((IPEndPoint)l.LocalEndpoint).Port; }
        _loopback = new Uri($"http://127.0.0.1:{port}");
        _tailnetUri = new Uri($"http://{_tailnet}:{port}");
        var settings = new WorkforceSettings
        {
            DataDirectory = Path.Combine(_dir, "cp"),
            Listen = _loopback.AbsoluteUri,
            HookRelayPath = Path.Combine(_dir, "relay.exe"),
            McpBusPath = Path.Combine(_dir, "bus.exe"),
            Telegram = new TelegramSettings { BotToken = FakeTelegram.Token, CeoUserId = 1, ApiBase = _tg.BaseAddress.AbsoluteUri },
            Claude = new ClaudeSettings { UseClassifier = false },
            McpServers = new Dictionary<string, McpServerSettings> { ["geco-calendar"] = new() { Command = "C:/geco/calendar.exe" } },
            Tailscale = new TailscaleSettings { Enabled = true },
        };
        _app = ControlPlaneApp.Build(settings, new ControlPlaneOverrides { DisableBackgroundLoops = true, SkipClaudeCheck = true });
        _parts = _app.Services.GetRequiredService<ControlPlaneParts>();
        await _app.StartAsync();
    }

    public async Task DisposeAsync()
    {
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
        await _tg.DisposeAsync();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static HttpClient Http() => new() { Timeout = TimeSpan.FromSeconds(20) };

    [Fact]
    public async Task Ascolta_su_loopback_e_sull_indirizzo_tailscale_e_l_indirizzo_pubblico_e_quello_tailscale()
    {
        if (_tailnet is null) return;
        using var http = Http();

        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync(new Uri(_loopback, "/healthz"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await http.GetAsync(new Uri(_tailnetUri, "/healthz"))).StatusCode); // lo stato interno non si espone alla rete
        Assert.Equal(_tailnetUri.GetLeftPart(UriPartial.Authority), _parts.PublicUri.GetLeftPart(UriPartial.Authority));
        Assert.True(TailnetAddress.IsTailnet(_tailnet));
    }

    [Fact]
    public async Task Un_nodo_si_registra_dalla_tailnet_con_la_sua_chiave_e_non_senza()
    {
        if (_tailnet is null) return;
        var key = _parts.Nodes.Keys.Enroll("node.pc-fisso");
        var caps = new[] { "claude-code" };

        var good = new NodeAgentClient(new HttpClient { BaseAddress = _tailnetUri }, "node.pc-fisso", key);
        Assert.Equal(CallResult.Ok, (await good.RegisterAsync(caps, default)).Result);
        Assert.True(_parts.Nodes.Nodes.Find("node.pc-fisso")!.IsReachable);

        var wrong = new NodeAgentClient(new HttpClient { BaseAddress = _tailnetUri }, "node.pc-fisso", new string('0', 64));
        await Assert.ThrowsAsync<NodeAuthenticationException>(() => wrong.RegisterAsync(caps, default));
    }

    [Fact]
    public async Task L_hook_dalla_tailnet_richiede_il_token_del_turno_di_quella_sessione_da_loopback_no()
    {
        if (_tailnet is null) return;
        var workspace = Path.Combine(_dir, "wt");
        Directory.CreateDirectory(workspace);
        var mine = Guid.NewGuid();
        var other = Guid.NewGuid();
        var myToken = InMemoryAgentSessionRegistry.NewBusToken();
        var otherToken = InMemoryAgentSessionRegistry.NewBusToken();
        var dev = new AgentIdentity("ops.dev", "personale");
        _parts.Sessions.Register(new AgentSession(mine, dev, "t", "s", "th", TrustLevel.Internal, myToken, null, workspace));
        _parts.Sessions.Register(new AgentSession(other, dev, "t2", "s2", "th2", TrustLevel.Internal, otherToken, null, workspace));
        string Payload(Guid session) => JsonSerializer.Serialize(new { hook_event_name = "PreToolUse", session_id = session.ToString(), tool_name = "Bash", tool_input = new { command = "dotnet build" }, tool_use_id = "tu1" });
        using var http = Http();

        async Task<HttpStatusCode> Post(Uri baseUri, Guid session, string? token)
        {
            var uri = new Uri(baseUri, "/hooks/pre-tool-use" + (token is null ? string.Empty : "?t=" + token));
            using var response = await http.PostAsync(uri, new StringContent(Payload(session), Encoding.UTF8, "application/json"));
            return response.StatusCode;
        }

        Assert.Equal(HttpStatusCode.Unauthorized, await Post(_tailnetUri, mine, null));            // nessun token
        Assert.Equal(HttpStatusCode.Unauthorized, await Post(_tailnetUri, mine, "token-sbagliato")); // token sbagliato
        Assert.Equal(HttpStatusCode.Unauthorized, await Post(_tailnetUri, mine, otherToken));        // il token di un'ALTRA sessione non vale
        Assert.Equal(HttpStatusCode.Unauthorized, await Post(_tailnetUri, Guid.NewGuid(), myToken)); // sessione sconosciuta
        Assert.Equal(HttpStatusCode.OK, await Post(_tailnetUri, mine, myToken));                     // il suo token: la decisione la prende il PolicyEngine
        Assert.Equal(HttpStatusCode.OK, await Post(_loopback, mine, null));                          // da questa macchina vale l'identità della sessione, come prima

        // e la decisione resta quella del PolicyEngine: un comando fuori catalogo è negato anche con il token giusto
        var forbidden = JsonSerializer.Serialize(new { hook_event_name = "PreToolUse", session_id = mine.ToString(), tool_name = "Bash", tool_input = new { command = "rm -rf ." }, tool_use_id = "tu2" });
        using var denied = await http.PostAsync(new Uri(_tailnetUri, "/hooks/pre-tool-use?t=" + myToken), new StringContent(forbidden, Encoding.UTF8, "application/json"));
        Assert.Contains("deny", await denied.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Il_bus_dalla_tailnet_richiede_il_token_di_turno()
    {
        if (_tailnet is null) return;
        var session = Guid.NewGuid();
        var token = InMemoryAgentSessionRegistry.NewBusToken();
        _parts.Sessions.Register(new AgentSession(session, new AgentIdentity("ops.dev", "personale"), "t", "s", "th", TrustLevel.Internal, token, null, _dir));
        using var http = Http();

        async Task<HttpStatusCode> Call(string? bearer)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(_tailnetUri, "/bus/tools/get_pending")) { Content = JsonContent.Create(new { }) };
            if (bearer is not null)
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
            using var response = await http.SendAsync(request);
            return response.StatusCode;
        }

        Assert.Equal(HttpStatusCode.Unauthorized, await Call(null));
        Assert.Equal(HttpStatusCode.Unauthorized, await Call("token-sbagliato"));
        Assert.Equal(HttpStatusCode.OK, await Call(token));
    }

    [Fact]
    public void Un_indirizzo_tailscale_configurato_che_non_e_dell_intervallo_e_un_errore_di_configurazione()
    {
        var settings = new WorkforceSettings { Telegram = new TelegramSettings { BotToken = "x", CeoUserId = 1 }, Tailscale = new TailscaleSettings { Enabled = true, Address = "192.168.1.50" } };
        Assert.Contains(settings.Validate(), e => e.Contains("Tailscale", StringComparison.Ordinal));
        Assert.DoesNotContain(new WorkforceSettings { Telegram = new TelegramSettings { BotToken = "x", CeoUserId = 1 }, Tailscale = new TailscaleSettings { Enabled = true, Address = "100.64.10.20" } }.Validate(), e => e.Contains("Tailscale", StringComparison.Ordinal));
    }

    [Fact]
    public void Con_Tailscale_attivo_ma_senza_indirizzo_l_avvio_fallisce_con_un_messaggio_chiaro()
    {
        if (_tailnet is not null) return; // qui c'è Tailscale: il caso non si può riprodurre
        var settings = new WorkforceSettings
        {
            DataDirectory = Path.Combine(_dir, "x"), Listen = "http://127.0.0.1:5197", HookRelayPath = "x", McpBusPath = "x",
            Telegram = new TelegramSettings { BotToken = FakeTelegram.Token, CeoUserId = 1, ApiBase = _tg.BaseAddress.AbsoluteUri },
            Tailscale = new TailscaleSettings { Enabled = true },
        };
        var ex = Assert.Throws<ControlPlaneStartupException>(() => ControlPlaneApp.Build(settings, new ControlPlaneOverrides { SkipClaudeCheck = true }));
        Assert.Contains(ex.Errors, e => e.Contains("Tailscale", StringComparison.Ordinal));
    }
}
