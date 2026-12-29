using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GECO.Omni.Workforce.ControlPlane;
using Xunit;

namespace GECO.Omni.Workforce.ControlPlane.Tests;

/// <summary>Il canale WhatsApp (D-03): firma dei webhook, lettura dei messaggi, invio con l'API Cloud.</summary>
public sealed class WhatsAppTests
{
    private const string Secret = "segreto-dell-app";

    private static string Sign(string body) => "sha256=" + Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(Secret), Encoding.UTF8.GetBytes(body)));

    private const string Payload = """
        {"object":"whatsapp_business_account","entry":[{"id":"1","changes":[{"field":"messages","value":{
          "messaging_product":"whatsapp",
          "messages":[
            {"from":"393331234567","id":"wamid.A","timestamp":"1","type":"text","text":{"body":"Buongiorno, mi interessa il corso"}},
            {"from":"+39 333 765 4321","id":"wamid.B","timestamp":"2","type":"image","image":{"id":"x"}},
            {"from":"393339999999","id":"wamid.C","timestamp":"3","type":"text","text":{"body":""}}
          ],
          "statuses":[{"id":"wamid.S","status":"delivered"}]}}]}]}
        """;

    [Fact]
    public void La_firma_giusta_passa_e_ogni_altra_no()
    {
        Assert.True(WhatsAppWebhook.VerifySignature(Secret, Encoding.UTF8.GetBytes(Payload), Sign(Payload)));
        Assert.False(WhatsAppWebhook.VerifySignature(Secret, Encoding.UTF8.GetBytes(Payload + " "), Sign(Payload)));    // corpo alterato
        Assert.False(WhatsAppWebhook.VerifySignature("altro-segreto", Encoding.UTF8.GetBytes(Payload), Sign(Payload)));
        Assert.False(WhatsAppWebhook.VerifySignature(Secret, Encoding.UTF8.GetBytes(Payload), null));
        Assert.False(WhatsAppWebhook.VerifySignature(Secret, Encoding.UTF8.GetBytes(Payload), "sha256=non-esadecimale"));
        Assert.False(WhatsAppWebhook.VerifySignature(Secret, Encoding.UTF8.GetBytes(Payload), "sha1=" + Sign(Payload)[7..]));
        Assert.False(WhatsAppWebhook.VerifySignature(string.Empty, Encoding.UTF8.GetBytes(Payload), Sign(Payload)));
    }

    [Fact]
    public void Si_leggono_solo_i_messaggi_di_testo_non_vuoti_e_il_resto_e_ignorato()
    {
        var messages = WhatsAppWebhook.Parse(Payload);

        var only = Assert.Single(messages);
        Assert.Equal(new WhatsAppInbound("wamid.A", "393331234567", "Buongiorno, mi interessa il corso"), only);
        Assert.Empty(WhatsAppWebhook.Parse("{ non è json"));
        Assert.Empty(WhatsAppWebhook.Parse("""{"entry":"x"}"""));
        Assert.Empty(WhatsAppWebhook.Parse("[]"));
    }

    [Theory]
    [InlineData("+39 333 123 4567", "393331234567")]
    [InlineData("0039 333 123 4567", "393331234567")]
    [InlineData("393331234567", "393331234567")]
    public void I_numeri_si_normalizzano_per_il_confronto_con_il_CRM(string input, string expected) =>
        Assert.Equal(expected, WhatsAppWebhook.NormalizePhone(input));

    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<(string Url, string? Auth, string Body)> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls.Add((request.RequestUri!.ToString(), request.Headers.Authorization?.ToString(), await request.Content!.ReadAsStringAsync(cancellationToken)));
            return respond(request);
        }
    }

    [Fact]
    public async Task L_invio_usa_l_API_Cloud_con_il_token_e_il_numero_normalizzato_senza_anteprima_dei_link()
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        var client = new WhatsAppCloudClient(new HttpClient(handler) { BaseAddress = new Uri("https://graph.example/v21.0/") }, "PHONE123", "token-di-accesso");

        await client.SendTextAsync("+39 333 123 4567", "Ciao Anna");

        var call = Assert.Single(handler.Calls);
        Assert.Equal("https://graph.example/v21.0/PHONE123/messages", call.Url);
        Assert.Equal("Bearer token-di-accesso", call.Auth);
        using var body = JsonDocument.Parse(call.Body);
        Assert.Equal("393331234567", body.RootElement.GetProperty("to").GetString());
        Assert.Equal("Ciao Anna", body.RootElement.GetProperty("text").GetProperty("body").GetString());
        Assert.False(body.RootElement.GetProperty("text").GetProperty("preview_url").GetBoolean());
    }

    [Fact]
    public async Task Una_risposta_di_errore_dell_API_e_un_errore_e_non_un_invio_riuscito()
    {
        var client = new WhatsAppCloudClient(new HttpClient(new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized))) { BaseAddress = new Uri("https://graph.example/") }, "P", "t");

        await Assert.ThrowsAsync<HttpRequestException>(async () => await client.SendTextAsync("393331234567", "x"));
    }

    [Fact]
    public async Task Senza_canale_configurato_nessun_invio_e_possibile_e_nessun_lead_esiste()
    {
        var disabled = new DisabledOutbound();

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await disabled.SendTextAsync("393331234567", "x"));
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await disabled.PostAsync("instagram", "x"));
        Assert.Null(await disabled.GetLeadAsync("personale", "lead1"));
        Assert.Null(await disabled.FindByPhoneAsync("personale", "393331234567"));
    }

    [Fact]
    public void I_segreti_mancanti_lasciano_il_canale_spento()
    {
        var dir = Path.Combine(Path.GetTempPath(), "wf-wa-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "token"), "tok\n");
            File.WriteAllText(Path.Combine(dir, "secret"), "sec");
            File.WriteAllText(Path.Combine(dir, "verify"), "   ");   // vuoto
            var settings = new WhatsAppSettings
            {
                Enabled = true, PhoneNumberId = "123", AccessTokenFile = Path.Combine(dir, "token"), AppSecretFile = Path.Combine(dir, "secret"), VerifyTokenFile = Path.Combine(dir, "verify"),
            };

            Assert.Null(WhatsAppSecrets.Read(settings));

            File.WriteAllText(Path.Combine(dir, "verify"), "verifica");
            var secrets = WhatsAppSecrets.Read(settings);
            Assert.Equal(new WhatsAppSecrets("tok", "sec", "verifica"), secrets);
            Assert.Null(WhatsAppSecrets.Read(new WhatsAppSettings { Enabled = true }));
        }
        finally { Directory.Delete(dir, true); }
    }
}
