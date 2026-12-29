using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using GECO.Omni.Workforce.HookRelay;
using Xunit;

namespace GECO.Omni.Workforce.HookRelay.Tests;

public sealed class RelayTests
{
    private const string Endpoint = "http://127.0.0.1:47123/hooks/pre-tool-use";
    private const string Deny = """{"hookSpecificOutput":{"hookEventName":"PreToolUse","permissionDecision":"deny","permissionDecisionReason":"no"}}""";
    private const string Payload = """{"hook_event_name":"PreToolUse","session_id":"00000000-0000-0000-0000-000000000001","tool_name":"Read","tool_input":{}}""";

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public string? Received { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Received = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            return respond(request);
        }
    }

    private static Handler Responding(HttpStatusCode status, string body) =>
        new(_ => new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });

    private static async Task<(int Exit, string Out, string Err)> Run(string[] args, string stdin, HttpMessageHandler handler, TimeSpan? timeout = null)
    {
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(stdin));
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var exit = await Relay.RunAsync(args, input, stdout, stderr, handler, timeout);
        return (exit, stdout.ToString(), stderr.ToString());
    }

    // ───────────── passa ciò che l'endpoint dice ─────────────

    [Fact]
    public async Task Inoltra_il_payload_e_restituisce_la_risposta_vuota_con_exit_0()
    {
        var handler = Responding(HttpStatusCode.OK, "{}");
        var (exit, output, _) = await Run([Endpoint], Payload, handler);

        Assert.Equal(Relay.Relayed, exit);
        Assert.Equal("{}", output);
        Assert.Equal(Payload, handler.Received);
    }

    [Fact]
    public async Task Una_negazione_dell_endpoint_arriva_a_Claude_Code()
    {
        var (exit, output, _) = await Run([Endpoint], Payload, Responding(HttpStatusCode.OK, Deny));
        Assert.Equal(Relay.Relayed, exit);
        Assert.Equal(Deny, output);
    }

    // ───────────── fail-closed: ogni errore blocca ─────────────

    [Theory]
    [InlineData("""{"hookSpecificOutput":{"hookEventName":"PreToolUse","permissionDecision":"allow"}}""")]
    [InlineData("""{"hookSpecificOutput":{"hookEventName":"PreToolUse","permissionDecision":"ask"}}""")]
    [InlineData("""{"hookSpecificOutput":{"hookEventName":"PostToolUse","permissionDecision":"deny"}}""")]
    [InlineData("""{"continue":true}""")]
    [InlineData("""{"hookSpecificOutput":{"hookEventName":"PreToolUse","permissionDecision":"deny"},"suppressOutput":true}""")]
    [InlineData("[]")]
    [InlineData("non json")]
    [InlineData("")]
    public async Task Una_risposta_che_non_e_vuota_ne_una_negazione_blocca(string body)
    {
        var (exit, output, err) = await Run([Endpoint], Payload, Responding(HttpStatusCode.OK, body));
        Assert.Equal(Relay.Block, exit);
        Assert.Equal(string.Empty, output);
        Assert.Contains("bloccata", err, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.NoContent)]
    public async Task Uno_stato_diverso_da_200_blocca(HttpStatusCode status)
    {
        var (exit, _, _) = await Run([Endpoint], Payload, Responding(status, "{}"));
        Assert.Equal(Relay.Block, exit);
    }

    [Fact]
    public async Task Un_endpoint_irraggiungibile_blocca()
    {
        var handler = new Handler(_ => throw new HttpRequestException("connessione rifiutata"));
        var (exit, _, err) = await Run([Endpoint], Payload, handler);
        Assert.Equal(Relay.Block, exit);
        Assert.Contains("non raggiungibile", err, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Un_endpoint_che_non_risponde_in_tempo_blocca()
    {
        var handler = new SlowHandler();
        var (exit, _, _) = await Run([Endpoint], Payload, handler, TimeSpan.FromMilliseconds(200));
        Assert.Equal(Relay.Block, exit);
    }

    private sealed class SlowHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            await Task.Delay(TimeSpan.FromSeconds(30), ct);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") };
        }
    }

    [Theory]
    [InlineData("http://192.168.1.10:8080/hook")]
    [InlineData("http://example.com/hook")]
    [InlineData("https://127.0.0.1:8080/hook")]
    [InlineData("http://127.0.0.1.example.com/hook")]
    [InlineData("file:///c:/hook")]
    public async Task Un_endpoint_non_locale_e_rifiutato_senza_inviare_nulla(string endpoint)
    {
        var handler = Responding(HttpStatusCode.OK, "{}");
        var (exit, _, _) = await Run([endpoint], Payload, handler);
        Assert.Equal(Relay.Block, exit);
        Assert.Null(handler.Received);
    }

    [Theory]
    [InlineData("http://100.64.10.20:5199/hooks/pre-tool-use?t=abc")]   // indirizzo Tailscale
    [InlineData("http://100.127.255.254:5199/hooks/pre-tool-use")]       // fine dell'intervallo 100.64.0.0/10
    [InlineData("http://pc-demo.tail000000.ts.net:5199/hooks/pre-tool-use")] // nome MagicDNS
    [InlineData("http://[fd7a:115c:a1e0::2c01:8b2f]:5199/hooks/pre-tool-use")] // IPv6 di Tailscale
    public async Task Un_endpoint_della_rete_Tailscale_e_ammesso_perche_il_traffico_e_cifrato_da_WireGuard(string endpoint)
    {
        var handler = Responding(HttpStatusCode.OK, "{}");
        var (exit, _, _) = await Run([endpoint], Payload, handler);
        Assert.Equal(Relay.Relayed, exit);
        Assert.NotNull(handler.Received);
    }

    [Theory]
    [InlineData("http://100.63.255.255:5199/hook")]        // appena sotto l'intervallo
    [InlineData("http://100.128.0.1:5199/hook")]           // appena sopra
    [InlineData("http://evil.ts.net.example.com/hook")]    // nome che SEMBRA tailnet
    [InlineData("http://ts.net.evil.com/hook")]
    [InlineData("http://[fd7b:115c:a1e0::1]:5199/hook")]
    public async Task Indirizzi_che_somigliano_a_quelli_di_Tailscale_ma_non_lo_sono_sono_rifiutati(string endpoint)
    {
        var handler = Responding(HttpStatusCode.OK, "{}");
        var (exit, _, _) = await Run([endpoint], Payload, handler);
        Assert.Equal(Relay.Block, exit);
        Assert.Null(handler.Received);
    }

    [Fact]
    public async Task Il_relay_allega_i_percorsi_reali_senza_cambiare_il_resto_della_richiesta()
    {
        var dir = Path.Combine(Path.GetTempPath(), "wf-relay-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "ws"));
        try
        {
            var payload = System.Text.Json.JsonSerializer.Serialize(new { hook_event_name = "PreToolUse", session_id = "00000000-0000-0000-0000-000000000001", cwd = Path.Combine(dir, "ws"), tool_name = "Read", tool_input = new { file_path = "src/A.cs", limit = 10 } });
            var handler = Responding(HttpStatusCode.OK, "{}");

            var (exit, _, _) = await Run([Endpoint], payload, handler);

            Assert.Equal(Relay.Relayed, exit);
            using var sent = System.Text.Json.JsonDocument.Parse(handler.Received!);
            Assert.Equal(Path.Combine(dir, "ws", "src", "A.cs"), sent.RootElement.GetProperty("geco_resolved_paths").GetProperty("file_path").GetString());
            Assert.Equal(10, sent.RootElement.GetProperty("tool_input").GetProperty("limit").GetInt32());        // il resto è intatto
            Assert.Equal("src/A.cs", sent.RootElement.GetProperty("tool_input").GetProperty("file_path").GetString()); // e il percorso scritto dall'agente non è toccato (l'hash dell'approvazione non cambia)
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task Senza_percorsi_o_con_un_payload_strano_il_relay_inoltra_la_richiesta_com_era()
    {
        var handler = Responding(HttpStatusCode.OK, "{}");
        var (_, _, _) = await Run([Endpoint], Payload, handler); // tool_input vuoto
        Assert.Equal(Payload, handler.Received);

        var odd = Responding(HttpStatusCode.OK, "{}");
        await Run([Endpoint], "[1,2,3]", odd);
        Assert.Equal("[1,2,3]", odd.Received);
    }

    [Fact]
    public async Task Il_token_del_turno_nell_indirizzo_non_finisce_mai_nei_messaggi_di_errore()
    {
        var (exit, _, err) = await Run(["http://192.168.1.10:8080/hook?t=SEGRETO-DEL-TURNO"], Payload, Responding(HttpStatusCode.OK, "{}"));
        Assert.Equal(Relay.Block, exit);
        Assert.DoesNotContain("SEGRETO", err, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData()]
    [InlineData("http://127.0.0.1:1/a", "extra")]
    [InlineData("non-un-url")]
    public async Task Argomenti_sbagliati_bloccano(params string[] args)
    {
        var (exit, _, _) = await Run(args, Payload, Responding(HttpStatusCode.OK, "{}"));
        Assert.Equal(Relay.Block, exit);
    }

    [Fact]
    public async Task Un_payload_vuoto_blocca()
    {
        var (exit, _, _) = await Run([Endpoint], string.Empty, Responding(HttpStatusCode.OK, "{}"));
        Assert.Equal(Relay.Block, exit);
    }

    [Fact]
    public async Task Un_payload_troppo_grande_blocca()
    {
        var (exit, _, _) = await Run([Endpoint], new string('x', 1024 * 1024 + 1), Responding(HttpStatusCode.OK, "{}"));
        Assert.Equal(Relay.Block, exit);
    }

    // ───────────── il processo vero ─────────────

    [Fact]
    public async Task Il_processo_esce_con_2_se_il_PolicyEngine_e_spento()
    {
        // Una porta libera su cui non ascolta nessuno.
        int port;
        using (var probe = new TcpListener(IPAddress.Loopback, 0))
        {
            probe.Start();
            port = ((IPEndPoint)probe.LocalEndpoint).Port;
        }

        var dll = Path.Combine(AppContext.BaseDirectory, "GECO.Omni.Workforce.HookRelay.dll");
        var psi = new ProcessStartInfo("dotnet")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add(dll);
        psi.ArgumentList.Add($"http://127.0.0.1:{port}/hooks/pre-tool-use");

        using var process = Process.Start(psi)!;
        await process.StandardInput.WriteAsync(Payload);
        process.StandardInput.Close();
        var stdout = await process.StandardOutput.ReadToEndAsync();
        var stderr = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync(new CancellationTokenSource(TimeSpan.FromSeconds(60)).Token);

        Assert.Equal(Relay.Block, process.ExitCode);
        Assert.Equal(string.Empty, stdout);
        Assert.Contains("bloccata", stderr, StringComparison.Ordinal);
    }
}
