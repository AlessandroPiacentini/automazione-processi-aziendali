using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using GECO.Omni.Workforce.ControlPlane;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace GECO.Omni.Workforce.ControlPlane.Tests;

/// <summary>Il webhook WhatsApp nel control plane vero: firma, allowlist dei lead, quarantena e consegna all'agente.</summary>
public sealed class WhatsAppEndToEndTests : IAsyncLifetime
{
    private const string AppSecret = "segreto-app";
    private const string VerifyToken = "verifica-123";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wf-wa-e2e-" + Guid.NewGuid().ToString("N"));
    private readonly TestClock _clock = new(new DateTimeOffset(2026, 11, 17, 9, 0, 0, TimeSpan.Zero));
    private readonly HttpClient _http = new();
    private FakeTelegram _tg = null!;
    private WebApplication _app = null!;
    private ControlPlaneParts _parts = null!;
    private Uri _base = null!;

    private sealed class Crm : ICrmClient
    {
        public ValueTask<IReadOnlyList<Lead>> NewLeadsAsync(string tenant, DateTimeOffset since, CancellationToken ct = default) => ValueTask.FromResult<IReadOnlyList<Lead>>([]);

        public ValueTask<Lead?> GetLeadAsync(string tenant, string leadId, CancellationToken ct = default) => ValueTask.FromResult<Lead?>(null);

        public ValueTask<Lead?> FindByPhoneAsync(string tenant, string phone, CancellationToken ct = default) =>
            ValueTask.FromResult<Lead?>(phone == "393331234567" ? new Lead("lead1", "Anna", phone, "nuovo", "sito", true, DateTimeOffset.UnixEpoch) : null);

        public ValueTask UpdateLeadAsync(string tenant, string leadId, string stage, string? note, CancellationToken ct = default) => ValueTask.CompletedTask;
    }

    private sealed class Model : IQuarantineModel
    {
        public ValueTask<string?> ExtractAsync(string instruction, string content, CancellationToken ct = default) =>
            ValueTask.FromResult<string?>("""{"intent":"interesse","sentiment":"positivo","lingua":"it","segnali_rischio":[],"citazione_breve":"Mi interessa il corso"}""");
    }

    public async Task InitializeAsync()
    {
        _tg = await FakeTelegram.StartAsync();
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "relay.exe"), "x");
        File.WriteAllText(Path.Combine(_dir, "bus.exe"), "x");
        File.WriteAllText(Path.Combine(_dir, "token"), "token-di-accesso");
        File.WriteAllText(Path.Combine(_dir, "secret"), AppSecret);
        File.WriteAllText(Path.Combine(_dir, "verify"), VerifyToken);
        int port;
        using (var l = new TcpListener(IPAddress.Loopback, 0)) { l.Start(); port = ((IPEndPoint)l.LocalEndpoint).Port; }
        _base = new Uri($"http://127.0.0.1:{port}");
        var settings = new WorkforceSettings
        {
            DataDirectory = Path.Combine(_dir, "cp"),
            Listen = _base.ToString().TrimEnd('/'),
            HookRelayPath = Path.Combine(_dir, "relay.exe"),
            McpBusPath = Path.Combine(_dir, "bus.exe"),
            Telegram = new TelegramSettings { BotToken = FakeTelegram.Token, CeoUserId = 1, ApiBase = _tg.BaseAddress.AbsoluteUri },
            Claude = new ClaudeSettings { UseClassifier = false },
            McpServers = new Dictionary<string, McpServerSettings> { ["geco-calendar"] = new() { Command = "C:/geco/calendar.exe" } },
            WhatsApp = new WhatsAppSettings { Enabled = true, PhoneNumberId = "123", AccessTokenFile = Path.Combine(_dir, "token"), AppSecretFile = Path.Combine(_dir, "secret"), VerifyTokenFile = Path.Combine(_dir, "verify") },
        };
        _app = ControlPlaneApp.Build(settings, new ControlPlaneOverrides { DisableBackgroundLoops = true, SkipClaudeCheck = true, Time = _clock, Crm = new Crm(), Quarantine = new Model(), WhatsAppSender = new DisabledOutbound() });
        _parts = _app.Services.GetRequiredService<ControlPlaneParts>();
        await _app.StartAsync();
    }

    public async Task DisposeAsync()
    {
        _http.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
        await _tg.DisposeAsync();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static string Body(string from, string id, string text) =>
        $$$"""{"entry":[{"changes":[{"value":{"messages":[{"from":"{{{from}}}","id":"{{{id}}}","type":"text","text":{"body":"{{{text}}}"}}]}}]}]}""";

    private static string Sign(string body) => "sha256=" + Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(AppSecret), Encoding.UTF8.GetBytes(body)));

    private async Task<HttpStatusCode> PostAsync(string body, string? signature)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(_base, "/webhooks/whatsapp")) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        if (signature is not null)
            request.Headers.Add("X-Hub-Signature-256", signature);
        using var response = await _http.SendAsync(request);
        return response.StatusCode;
    }

    [Fact]
    public async Task Un_messaggio_firmato_di_un_lead_arriva_all_agente_di_setting_ripulito()
    {
        var body = Body("393331234567", "wamid.1", "Mi interessa il corso");

        Assert.Equal(HttpStatusCode.OK, await PostAsync(body, Sign(body)));

        var task = Assert.Single(await _parts.Bus.LeaseAsync(AddressKind.Agent, 50, TimeSpan.FromMinutes(1)));
        Assert.Equal(BusAddress.Agent("sales.lead-setting"), task.To);
        Assert.Equal(TrustLevel.ExternalSanitized, task.Trust);
        Assert.Equal("lead1", task.Payload.GetProperty("riferimento").GetString());
    }

    [Fact]
    public async Task Senza_firma_o_con_firma_sbagliata_nulla_entra_e_l_audit_lo_registra()
    {
        var body = Body("393331234567", "wamid.2", "Mi interessa il corso");

        Assert.Equal(HttpStatusCode.Unauthorized, await PostAsync(body, null));
        Assert.Equal(HttpStatusCode.Unauthorized, await PostAsync(body, "sha256=" + new string('0', 64)));

        Assert.Empty(await _parts.Bus.LeaseAsync(AddressKind.Agent, 50, TimeSpan.FromMinutes(1)));
        Assert.Contains(await _parts.Audit.GetRecentAsync("personale", 50), e => e.Event.SubjectId == "firma_non_valida");
    }

    [Fact]
    public async Task Un_numero_che_non_e_un_lead_del_CRM_viene_scartato_anche_con_la_firma_giusta()
    {
        var body = Body("393339990000", "wamid.3", "Ciao sono uno sconosciuto");

        Assert.Equal(HttpStatusCode.OK, await PostAsync(body, Sign(body)));

        Assert.Empty(await _parts.Bus.LeaseAsync(AddressKind.Agent, 50, TimeSpan.FromMinutes(1)));
        Assert.Contains(await _parts.Audit.GetRecentAsync("personale", 50), e => e.Event.SubjectId == "mittente_sconosciuto");
    }

    [Fact]
    public async Task La_stessa_consegna_ripetuta_da_Meta_non_crea_due_compiti()
    {
        var body = Body("393331234567", "wamid.4", "Mi interessa il corso");

        await PostAsync(body, Sign(body));
        await PostAsync(body, Sign(body));

        Assert.Single(await _parts.Bus.LeaseAsync(AddressKind.Agent, 50, TimeSpan.FromMinutes(1)));
    }

    [Fact]
    public async Task La_verifica_dell_endpoint_risponde_solo_con_il_token_giusto()
    {
        var ok = await _http.GetAsync(new Uri(_base, $"/webhooks/whatsapp?hub.mode=subscribe&hub.verify_token={VerifyToken}&hub.challenge=abc123"));
        var bad = await _http.GetAsync(new Uri(_base, "/webhooks/whatsapp?hub.mode=subscribe&hub.verify_token=sbagliato&hub.challenge=abc123"));

        Assert.Equal("abc123", await ok.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Forbidden, bad.StatusCode);
    }

    [Fact]
    public async Task Un_corpo_enorme_e_rifiutato_prima_di_essere_letto()
    {
        var big = new string('x', 300 * 1024);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, await PostAsync(big, Sign(big)));
    }
}
