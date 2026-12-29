using System.Diagnostics;
using System.Net;
using System.Text.Json;
using GECO.Omni.Workforce.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Xunit;

namespace GECO.Omni.Workforce.Mcp.Bus.Tests;

/// <summary>Un finto API del bus su loopback: registra ciò che riceve e risponde come il control plane.</summary>
internal sealed class FakeBusApi : IAsyncDisposable
{
    private readonly WebApplication _app;

    public List<(string Tool, string? Authorization, string Body)> Calls { get; } = [];
    public Func<string, (int Status, string Json)> Respond { get; set; } = _ => (200, """{"ok":true,"text":"fatto"}""");
    public Uri Endpoint { get; private set; } = null!;

    private FakeBusApi(WebApplication app) => _app = app;

    public static async Task<FakeBusApi> StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var app = builder.Build();
        var fake = new FakeBusApi(app);
        app.MapPost("/bus/tools/{tool}", async (string tool, HttpRequest request) =>
        {
            using var reader = new StreamReader(request.Body);
            var body = await reader.ReadToEndAsync();
            lock (fake.Calls) fake.Calls.Add((tool, request.Headers.Authorization.ToString(), body));
            var (status, json) = fake.Respond(tool);
            return Results.Content(json, "application/json", statusCode: status);
        });
        await app.StartAsync();
        var address = app.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>()
            .Features.Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()!.Addresses.First();
        fake.Endpoint = new Uri(address.TrimEnd('/') + "/bus/");
        return fake;
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}

public sealed class GecoBusTests
{
    private const string Token = "token-di-turno-abbastanza-lungo-0123456789";

    private static JsonElement Args(string json) => JsonDocument.Parse(json).RootElement.Clone();

    // ───────────── configurazione ─────────────

    [Fact]
    public void La_connessione_viene_dall_ambiente()
    {
        var env = new Dictionary<string, string?> { [BusConnection.EndpointVariable] = "http://127.0.0.1:5199/bus", [BusConnection.TokenVariable] = Token };
        var c = BusConnection.FromEnvironment(k => env.GetValueOrDefault(k));
        Assert.Equal("http://127.0.0.1:5199/bus/", c.Endpoint.AbsoluteUri);
        Assert.Equal(Token, c.Token);
    }

    [Theory]
    [InlineData(null, Token)]
    [InlineData("", Token)]
    [InlineData("http://127.0.0.1:5199/bus", null)]
    [InlineData("http://127.0.0.1:5199/bus", "")]
    [InlineData("http://127.0.0.1:5199/bus", "corto")]
    [InlineData("http://127.0.0.1:5199/bus", "con spazi dentro il token abbastanza lungo 0123")]
    [InlineData("https://127.0.0.1:5199/bus", Token)]
    [InlineData("http://example.com/bus", Token)]
    [InlineData("http://10.0.0.5:5199/bus", Token)]
    [InlineData("file:///etc/passwd", Token)]
    [InlineData("non un url", Token)]
    public void Ambiente_incompleto_o_con_endpoint_non_locale_e_rifiutato(string? endpoint, string? token)
    {
        var env = new Dictionary<string, string?> { [BusConnection.EndpointVariable] = endpoint, [BusConnection.TokenVariable] = token };
        Assert.Throws<ArgumentException>(() => BusConnection.FromEnvironment(k => env.GetValueOrDefault(k)));
    }

    [Theory]
    [InlineData("http://localhost:5199/bus")]
    [InlineData("http://[::1]:5199/bus")]
    public void Localhost_e_ipv6_loopback_sono_ammessi(string endpoint) =>
        Assert.NotNull(BusConnection.Create(endpoint, Token));

    [Fact]
    public void I_messaggi_di_errore_di_configurazione_non_contengono_il_token()
    {
        var ex = Assert.Throws<ArgumentException>(() => BusConnection.Create("http://example.com/bus", Token));
        Assert.DoesNotContain(Token, ex.Message, StringComparison.Ordinal);
    }

    // ───────────── definizioni ─────────────

    [Fact]
    public void I_tool_hanno_nomi_unici_schemi_chiusi_e_nessun_parametro_di_identita()
    {
        var names = BusToolDefinitions.All.Select(t => t.Name).ToList();
        Assert.Equal(names.Count, names.Distinct().Count());
        Assert.Equal(["notify_user", "ask_user", "request_approval", "get_pending", "report_progress", "complete_task", "fail_task", "escalate", "delegate_task", "get_org_info", "preview_hire", "propose_hire", "preview_team", "propose_team", "preview_department", "propose_department", "hand_over", "get_departments", "list_work_items", "open_work_item", "record_verdict", "run_verification", "prepare_merge", "request_merge", "get_lead", "send_outbound", "book_call", "send_to_agent"], names);

        foreach (var tool in BusToolDefinitions.All)
        {
            Assert.False(tool.InputSchema.GetProperty("additionalProperties").GetBoolean(), tool.Name);
            Assert.StartsWith("mcp__geco-bus__", tool.QualifiedName, StringComparison.Ordinal);
            if (tool.InputSchema.TryGetProperty("properties", out var props))
            {
                foreach (var forbidden in new[] { "from", "tenant", "agent", "agent_id", "trust", "token", "mittente" })
                    Assert.False(props.TryGetProperty(forbidden, out _), $"{tool.Name} accetta '{forbidden}'");
            }
        }
        Assert.Same(BusToolDefinitions.Find("ask_user"), BusToolDefinitions.All[1]);
        Assert.Null(BusToolDefinitions.Find("rm_rf"));
    }

    // ───────────── client ─────────────

    private static BusClient Client(FakeBusApi api) =>
        new(new HttpClient { Timeout = Timeout.InfiniteTimeSpan }, BusConnection.Create(api.Endpoint.AbsoluteUri, Token));

    [Fact]
    public async Task Il_client_manda_il_token_nell_header_e_gli_argomenti_nel_corpo()
    {
        await using var api = await FakeBusApi.StartAsync();

        var result = await Client(api).CallAsync("notify_user", Args("""{"text":"ciao"}"""), CancellationToken.None);

        Assert.True(result.Ok);
        Assert.Equal("fatto", result.Text);
        var call = Assert.Single(api.Calls);
        Assert.Equal("notify_user", call.Tool);
        Assert.Equal("Bearer " + Token, call.Authorization);
        Assert.Equal("""{"text":"ciao"}""", call.Body);
        Assert.DoesNotContain(Token, call.Body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    public async Task Un_token_scaduto_o_revocato_e_un_errore_chiaro_senza_dettagli(int status)
    {
        await using var api = await FakeBusApi.StartAsync();
        api.Respond = _ => (status, """{"ok":false,"text":"segreto interno"}""");

        var result = await Client(api).CallAsync("notify_user", Args("{}"), CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Contains("token", result.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("segreto interno", result.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Un_rifiuto_del_bus_arriva_al_modello_con_il_suo_motivo()
    {
        await using var api = await FakeBusApi.StartAsync();
        api.Respond = _ => (200, """{"ok":false,"text":"ORG-1: non è un tuo riporto"}""");

        var result = await Client(api).CallAsync("delegate_task", Args("{}"), CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Equal("ORG-1: non è un tuo riporto", result.Text);
    }

    [Theory]
    [InlineData("non json")]
    [InlineData("")]
    [InlineData("[1,2]")]
    public async Task Una_risposta_illeggibile_non_e_un_successo(string body)
    {
        await using var api = await FakeBusApi.StartAsync();
        api.Respond = _ => (200, body);
        Assert.False((await Client(api).CallAsync("notify_user", Args("{}"), CancellationToken.None)).Ok);
    }

    [Fact]
    public async Task Un_errore_http_con_corpo_ok_true_non_e_un_successo()
    {
        await using var api = await FakeBusApi.StartAsync();
        api.Respond = _ => (500, """{"ok":true,"text":"boh"}""");
        Assert.False((await Client(api).CallAsync("notify_user", Args("{}"), CancellationToken.None)).Ok);
    }

    [Fact]
    public async Task Un_bus_spento_e_un_errore_non_un_eccezione_e_il_token_non_compare()
    {
        var api = await FakeBusApi.StartAsync();
        var client = Client(api);
        await api.DisposeAsync();

        var result = await client.CallAsync("notify_user", Args("{}"), CancellationToken.None);

        Assert.False(result.Ok);
        Assert.DoesNotContain(Token, result.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Argomenti_enormi_non_partono()
    {
        await using var api = await FakeBusApi.StartAsync();
        var big = Args("{\"text\":\"" + new string('x', BusClient.MaxArgumentBytes + 10) + "\"}");

        var result = await Client(api).CallAsync("notify_user", big, CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Empty(api.Calls);
    }

    [Fact]
    public async Task L_annullamento_del_chiamante_si_propaga()
    {
        await using var api = await FakeBusApi.StartAsync();
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await Client(api).CallAsync("notify_user", Args("{}"), cts.Token));
    }

    // ───────────── il server vero su stdio ─────────────

    [Fact]
    public async Task Il_server_stdio_espone_i_dieci_tool_e_inoltra_con_il_token_dell_ambiente()
    {
        await using var api = await FakeBusApi.StartAsync();
        var psi = new ProcessStartInfo("dotnet")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add(BusDll());
        psi.Environment[BusConnection.EndpointVariable] = api.Endpoint.AbsoluteUri;
        psi.Environment[BusConnection.TokenVariable] = Token;

        using var process = Process.Start(psi)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        _ = process.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            var init = await Call(process, 1, "initialize", new { protocolVersion = "2025-06-18", capabilities = new { }, clientInfo = new { name = "test", version = "1" } }, timeout.Token);
            Assert.Equal("geco-bus", init.GetProperty("result").GetProperty("serverInfo").GetProperty("name").GetString());
            await Send(process, new { jsonrpc = "2.0", method = "notifications/initialized" });

            var list = await Call(process, 2, "tools/list", new { }, timeout.Token);
            var tools = list.GetProperty("result").GetProperty("tools").EnumerateArray().Select(t => t.GetProperty("name").GetString()).ToList();
            Assert.Equal(BusToolDefinitions.All.Select(t => t.Name), tools);

            var ok = await Call(process, 3, "tools/call", new { name = "notify_user", arguments = new { text = "Agenda pronta", priority = "normal", category = "outcome" } }, timeout.Token);
            Assert.False(ok.GetProperty("result").TryGetProperty("isError", out var isErr) && isErr.GetBoolean(), ok.GetRawText());

            api.Respond = _ => (200, """{"ok":false,"text":"non puoi"}""");
            var refused = await Call(process, 4, "tools/call", new { name = "complete_task", arguments = new { esito = "x", motivazione = "dieci caratteri" } }, timeout.Token);
            Assert.True(refused.GetProperty("result").GetProperty("isError").GetBoolean(), refused.GetRawText());
        }
        finally
        {
            process.StandardInput.Close();
            if (!process.WaitForExit(10_000))
                process.Kill(entireProcessTree: true);
        }

        Assert.Equal(["notify_user", "complete_task"], api.Calls.Select(c => c.Tool));
        Assert.All(api.Calls, c => Assert.Equal("Bearer " + Token, c.Authorization));
        Assert.Contains("Agenda pronta", api.Calls[0].Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Il_testo_accentato_attraversa_stdio_e_http_senza_storpiarsi()
    {
        await using var api = await FakeBusApi.StartAsync();
        var psi = new ProcessStartInfo("dotnet")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            StandardInputEncoding = new System.Text.UTF8Encoding(false),
            StandardOutputEncoding = new System.Text.UTF8Encoding(false),
        };
        psi.ArgumentList.Add(BusDll());
        psi.Environment[BusConnection.EndpointVariable] = api.Endpoint.AbsoluteUri;
        psi.Environment[BusConnection.TokenVariable] = Token;
        const string text = "Perché è già fatto: 14:00 → 15:00 – 100 € ✓";

        using var process = Process.Start(psi)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        _ = process.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            await Call(process, 1, "initialize", new { protocolVersion = "2025-06-18", capabilities = new { }, clientInfo = new { name = "test", version = "1" } }, timeout.Token);
            await Send(process, new { jsonrpc = "2.0", method = "notifications/initialized" });
            var result = await Call(process, 2, "tools/call", new { name = "notify_user", arguments = new { text, priority = "low", category = "info" } }, timeout.Token);
            Assert.False(result.GetProperty("result").TryGetProperty("isError", out var e) && e.GetBoolean(), result.GetRawText());
        }
        finally
        {
            process.StandardInput.Close();
            if (!process.WaitForExit(10_000))
                process.Kill(entireProcessTree: true);
        }

        var forwarded = JsonDocument.Parse(Assert.Single(api.Calls).Body).RootElement.GetProperty("text").GetString();
        Assert.Equal(text, forwarded);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("http://example.com/bus", Token)]
    [InlineData("http://127.0.0.1:1/bus", "corto")]
    public async Task Senza_configurazione_valida_il_server_non_parte_e_non_stampa_il_token(string? endpoint, string? token)
    {
        var psi = new ProcessStartInfo("dotnet") { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        psi.ArgumentList.Add(BusDll());
        psi.Environment.Remove(BusConnection.EndpointVariable);
        psi.Environment.Remove(BusConnection.TokenVariable);
        if (endpoint is not null) psi.Environment[BusConnection.EndpointVariable] = endpoint;
        if (token is not null) psi.Environment[BusConnection.TokenVariable] = token;

        using var process = Process.Start(psi)!;
        var stderr = await process.StandardError.ReadToEndAsync();
        Assert.True(process.WaitForExit(30_000));

        Assert.Equal(2, process.ExitCode);
        Assert.StartsWith("geco-bus:", stderr, StringComparison.Ordinal);
        Assert.DoesNotContain(Token, stderr, StringComparison.Ordinal);
    }

    /// <summary>
    /// Il server si avvia dalla cartella di installazione del suo progetto (come farà il Node Agent): dalla cartella dei test
    /// mancherebbero le dll del generic host.
    /// </summary>
    private static string BusDll()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        var configuration = dir.Parent!.Name; // .../bin/<Configuration>/net10.0/
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "GECO.Omni.Workforce.slnx")))
            dir = dir.Parent;
        return Path.Combine(dir!.FullName, "src", "GECO.Omni.Workforce.Mcp.Bus", "bin", configuration, "net10.0", "GECO.Omni.Workforce.Mcp.Bus.dll");
    }

    private static async Task Send(Process process, object message)
    {
        await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(message));
        await process.StandardInput.FlushAsync();
    }

    private static async Task<JsonElement> Call(Process process, int id, string method, object @params, CancellationToken ct)
    {
        await Send(process, new { jsonrpc = "2.0", id, method, @params });
        while (true)
        {
            var line = await process.StandardOutput.ReadLineAsync(ct) ?? throw new InvalidOperationException("Il server ha chiuso stdout.");
            if (string.IsNullOrWhiteSpace(line))
                continue;
            var doc = JsonDocument.Parse(line).RootElement.Clone();
            if (doc.TryGetProperty("id", out var rid) && rid.ValueKind == JsonValueKind.Number && rid.GetInt32() == id)
                return doc;
        }
    }
}
