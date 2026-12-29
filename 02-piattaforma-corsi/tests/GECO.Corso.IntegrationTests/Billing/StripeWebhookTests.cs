using System.Net;
using System.Security.Cryptography;
using System.Text;
using GECO.Corso.Domain.Entities;
using GECO.Corso.Domain.Enums;
using GECO.Corso.IntegrationTests.Infrastructure;
using GECO.Corso.Web.Billing;
using GECO.Corso.Web.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GECO.Corso.IntegrationTests.Billing;

/// <summary>Costruisce webhook Stripe firmati come li firma Stripe: t=timestamp,v1=HMAC-SHA256(secret, "timestamp.payload").</summary>
public static class Webhook
{
    public static string Firma(string payload, string secret = CorsoWebApplicationFactory.StripeWebhookSecret, long? ts = null)
    {
        var t = ts ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var hmac = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{t}.{payload}"));
        return $"t={t},v1={Convert.ToHexString(hmac).ToLowerInvariant()}";
    }

    public static string Evento(string id, string tipo, string oggettoJson)
        => "{\"id\":\"" + id + "\",\"object\":\"event\",\"api_version\":\"2025-01-27.acacia\",\"created\":"
           + DateTimeOffset.UtcNow.ToUnixTimeSeconds() + ",\"livemode\":false,\"pending_webhooks\":1,\"request\":{\"id\":null,\"idempotency_key\":null},\"type\":\"" + tipo
           + "\",\"data\":{\"object\":" + oggettoJson + "}}";

    public static string Sessione(string sessionId, string email, string piano, string pagamento = "paid", string app = "corso",
        string paymentIntent = "pi_1", long importo = 99900, string? nome = "Mario Rossi", bool conMetadata = true)
    {
        var meta = conMetadata ? $$"""{"app":"{{app}}","piano":"{{piano}}","creatoDa":"admin"}""" : "{}";
        var det = $$"""{"email":"{{email}}","name":{{(nome is null ? "null" : "\"" + nome + "\"")}}}""";
        return $$"""{"id":"{{sessionId}}","object":"checkout.session","amount_total":{{importo}},"currency":"eur","customer_details":{{det}},"metadata":{{meta}},"mode":"payment","payment_intent":"{{paymentIntent}}","payment_status":"{{pagamento}}","status":"complete"}""";
    }

    public static string Charge(string pi, long importo = 99900, long rimborsato = 99900)
        => $$"""{"id":"ch_1","object":"charge","amount":{{importo}},"amount_refunded":{{rimborsato}},"currency":"eur","payment_intent":"{{pi}}","refunded":true}""";

    public static string Dispute(string pi)
        => $$"""{"id":"dp_1","object":"dispute","amount":99900,"currency":"eur","charge":"ch_1","payment_intent":"{{pi}}","reason":"fraudulent","status":"needs_response"}""";

    public static Task<HttpResponseMessage> InviaAsync(HttpClient c, string payload, string? firma = null, bool senzaFirma = false)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/stripe/webhook") { Content = new StringContent(payload, Encoding.UTF8, "application/json") };
        if (!senzaFirma) req.Headers.Add("Stripe-Signature", firma ?? Firma(payload));
        return c.SendAsync(req);
    }
}

public class StripeWebhookTests
{
    private static CorsoWebApplicationFactory Nuova() => new() { StripeAbilitato = true };

    private static async Task<(HttpResponseMessage r, string payload)> ConsegnaAsync(CorsoWebApplicationFactory f, string evtId, string tipo, string oggetto)
    {
        var payload = Webhook.Evento(evtId, tipo, oggetto);
        return (await Webhook.InviaAsync(f.NewClient(), payload), payload);
    }

    // ---------- firma ----------

    [Fact]
    public async Task Senza_header_o_con_firma_sbagliata_e_400_e_non_cambia_nulla()
    {
        using var f = Nuova();
        var payload = Webhook.Evento("evt_1", "checkout.session.completed", Webhook.Sessione("cs_1", "a@test.it", "Base"));
        var c = f.NewClient();

        Assert.Equal(HttpStatusCode.BadRequest, (await Webhook.InviaAsync(c, payload, senzaFirma: true)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Webhook.InviaAsync(c, payload, firma: Webhook.Firma(payload, "whsec_altro_segreto"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Webhook.InviaAsync(c, payload, firma: "t=1,v1=00")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Webhook.InviaAsync(c, payload, firma: "")).StatusCode);

        // payload manomesso dopo la firma
        var firma = Webhook.Firma(payload);
        Assert.Equal(HttpStatusCode.BadRequest, (await Webhook.InviaAsync(c, payload.Replace("a@test.it", "b@test.it"), firma)).StatusCode);

        // firma vecchia di oltre 5 minuti (replay)
        var vecchia = Webhook.Firma(payload, ts: DateTimeOffset.UtcNow.AddMinutes(-10).ToUnixTimeSeconds());
        Assert.Equal(HttpStatusCode.BadRequest, (await Webhook.InviaAsync(c, payload, vecchia)).StatusCode);

        Assert.Equal(0, await f.WithDbAsync((db, _) => db.Users.CountAsync()));
        Assert.Equal(0, await f.WithDbAsync((db, _) => db.Pagamenti.CountAsync()));
        Assert.Empty(f.Mail.Sent);
    }

    [Fact]
    public async Task Con_i_pagamenti_spenti_il_webhook_non_esiste()
    {
        using var f = new CorsoWebApplicationFactory(); // Stripe non configurato
        var payload = Webhook.Evento("evt_1", "checkout.session.completed", Webhook.Sessione("cs_1", "a@test.it", "Base"));
        Assert.Equal(HttpStatusCode.NotFound, (await Webhook.InviaAsync(f.NewClient(), payload)).StatusCode);
        Assert.Equal(0, await f.WithDbAsync((db, _) => db.Users.CountAsync()));
    }

    // ---------- pagamento riuscito ----------

    [Fact]
    public async Task Pagamento_riuscito_crea_lo_studente_con_il_piano_pagato_e_manda_l_invito()
    {
        using var f = Nuova();
        f.Lookup.Metodo = "klarna";
        var (r, _) = await ConsegnaAsync(f, "evt_1", "checkout.session.completed", Webhook.Sessione("cs_1", "Nuovo@Test.it", "Avanzato"));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);

        var s = await f.WithDbAsync((db, _) => db.Users.AsNoTracking().SingleAsync());
        Assert.Equal("Nuovo@Test.it", s.Email);
        Assert.Equal(Piano.Avanzato, s.Piano);
        Assert.Equal(StatoStudente.Attivo, s.Stato);
        Assert.Equal("Mario Rossi", s.Nome);
        Assert.False(s.EmailConfirmed);          // la password la sceglie con l'invito
        Assert.Null(s.PasswordHash);

        var p = await f.WithDbAsync((db, _) => db.Pagamenti.AsNoTracking().SingleAsync());
        Assert.Equal(StatoPagamento.Pagato, p.Stato);
        Assert.Equal(99900, p.ImportoCentesimi);
        Assert.Equal("eur", p.Valuta);
        Assert.Equal("klarna", p.Metodo);
        Assert.Equal(Piano.Avanzato, p.Piano);
        Assert.Equal(s.Id, p.StudenteId);
        Assert.False(p.DaRivedere);

        var mail = Assert.Single(Inviti(f));
        Assert.Equal("Nuovo@Test.it", mail.To);
        Assert.Contains("https://corso.test/invito?u=", mail.Text);
        Assert.True(await f.WithDbAsync((db, _) => db.Eventi.AnyAsync(e => e.Tipo == TipoEvento.PagamentoRicevuto && e.StudenteId == s.Id)));
        var conferma = Assert.Single(Conferme(f));          // la conferma dell'ordine parte sempre, oltre all'invito
        Assert.Equal("Nuovo@Test.it", conferma.To);
        Assert.Contains("Totale pagato", conferma.Text);
        Assert.Contains("non è una fattura", conferma.Text);
    }

    [Fact]
    public async Task Il_link_dell_invito_dopo_il_pagamento_funziona_davvero()
    {
        using var f = Nuova();
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", Webhook.Sessione("cs_1", "n@test.it", "Base"));
        var link = System.Text.RegularExpressions.Regex.Match(Inviti(f).Single().Text, @"https://corso\.test(/invito\?[^\s]+)").Groups[1].Value;
        var c = f.NewClient();
        var ok = await HttpHelpers.PostFormAsync(c, link, new Dictionary<string, string>
            { ["Input.Password"] = "una-password-lunga", ["Input.Conferma"] = "una-password-lunga" });
        Assert.Equal(HttpStatusCode.Redirect, ok.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/")).StatusCode);
    }

    [Fact]
    public async Task Senza_nome_nel_checkout_si_usa_la_parte_locale_dell_email()
    {
        using var f = Nuova();
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", Webhook.Sessione("cs_1", "luisa.verdi@test.it", "Base", nome: null));
        Assert.Equal("luisa.verdi", (await f.WithDbAsync((db, _) => db.Users.AsNoTracking().SingleAsync())).Nome);
    }

    [Fact]
    public async Task Se_l_email_non_parte_il_webhook_riesce_lo_stesso_e_lo_studente_c_e()
    {
        using var f = Nuova();
        f.Mail.Fail = true;
        var (r, _) = await ConsegnaAsync(f, "evt_1", "checkout.session.completed", Webhook.Sessione("cs_1", "a@test.it", "Base"));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(1, await f.WithDbAsync((db, _) => db.Users.CountAsync()));
        Assert.Equal(StatoPagamento.Pagato, (await f.WithDbAsync((db, _) => db.Pagamenti.AsNoTracking().SingleAsync())).Stato);
    }

    // ---------- idempotenza ----------

    [Fact]
    public async Task Lo_stesso_evento_consegnato_due_volte_si_esegue_una_volta_sola()
    {
        using var f = Nuova();
        var payload = Webhook.Evento("evt_dup", "checkout.session.completed", Webhook.Sessione("cs_1", "a@test.it", "Base"));
        var c = f.NewClient();
        Assert.Equal(HttpStatusCode.OK, (await Webhook.InviaAsync(c, payload)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Webhook.InviaAsync(c, payload)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Webhook.InviaAsync(c, payload)).StatusCode);

        Assert.Equal(1, await f.WithDbAsync((db, _) => db.Users.CountAsync()));
        Assert.Equal(1, await f.WithDbAsync((db, _) => db.Pagamenti.CountAsync()));
        Assert.Equal(1, await f.WithDbAsync((db, _) => db.StripeEventi.CountAsync()));
        Assert.Single(Inviti(f));
        Assert.Single(Conferme(f));
    }

    [Fact]
    public async Task Consegne_dello_stesso_evento_in_parallelo_non_duplicano_nulla()
    {
        using var f = Nuova();
        var payload = Webhook.Evento("evt_par", "checkout.session.completed", Webhook.Sessione("cs_1", "a@test.it", "Pro"));
        var firma = Webhook.Firma(payload);
        var risposte = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Webhook.InviaAsync(f.NewClient(), payload, firma)));

        Assert.All(risposte, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Equal(1, await f.WithDbAsync((db, _) => db.Users.CountAsync()));
        Assert.Equal(1, await f.WithDbAsync((db, _) => db.Pagamenti.CountAsync()));
        Assert.Single(Inviti(f));
        Assert.Single(Conferme(f));
    }

    [Fact]
    public async Task Eventi_diversi_per_la_stessa_sessione_non_creano_un_secondo_pagamento()
    {
        using var f = Nuova();
        await ConsegnaAsync(f, "evt_a", "checkout.session.completed", Webhook.Sessione("cs_1", "a@test.it", "Base"));
        await ConsegnaAsync(f, "evt_b", "checkout.session.async_payment_succeeded", Webhook.Sessione("cs_1", "a@test.it", "Base"));
        Assert.Equal(1, await f.WithDbAsync((db, _) => db.Pagamenti.CountAsync()));
        Assert.Equal(1, await f.WithDbAsync((db, _) => db.Users.CountAsync()));
        Assert.Single(Inviti(f));
        Assert.Single(Conferme(f));
    }

    private static List<GECO.Corso.Infrastructure.Mailing.MailMessageData> Inviti(CorsoWebApplicationFactory f) => f.Mail.Sent.Where(m => m.Subject.StartsWith("Il tuo accesso")).ToList();
    private static List<GECO.Corso.Infrastructure.Mailing.MailMessageData> Conferme(CorsoWebApplicationFactory f) => f.Mail.Sent.Where(m => m.Subject.StartsWith("Conferma del tuo ordine")).ToList();

    // ---------- filtro app=corso ----------

    [Theory]
    [InlineData("altra-app")]
    [InlineData("academy")]
    [InlineData("")]
    public async Task Sessioni_di_altre_app_dello_stesso_account_Stripe_si_ignorano(string app)
    {
        using var f = Nuova();
        var (r, _) = await ConsegnaAsync(f, "evt_1", "checkout.session.completed", Webhook.Sessione("cs_1", "a@test.it", "Base", app: app));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(0, await f.WithDbAsync((db, _) => db.Users.CountAsync()));
        Assert.Equal(0, await f.WithDbAsync((db, _) => db.Pagamenti.CountAsync()));
        Assert.Equal(0, await f.WithDbAsync((db, _) => db.StripeEventi.CountAsync()));
        Assert.Empty(f.Mail.Sent);
    }

    [Fact]
    public async Task Sessioni_senza_metadata_e_altri_tipi_di_evento_si_ignorano()
    {
        using var f = Nuova();
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", Webhook.Sessione("cs_1", "a@test.it", "Base", conMetadata: false));
        await ConsegnaAsync(f, "evt_2", "customer.subscription.created", """{"id":"sub_1","object":"subscription","metadata":{"app":"corso"}}""");
        await ConsegnaAsync(f, "evt_3", "invoice.payment_succeeded", """{"id":"in_1","object":"invoice"}""");
        Assert.Equal(0, await f.WithDbAsync((db, _) => db.Users.CountAsync()));
        Assert.Equal(0, await f.WithDbAsync((db, _) => db.StripeEventi.CountAsync()));
    }

    // ---------- studente già esistente ----------

    [Fact]
    public async Task Upgrade_se_l_email_esiste_gia_con_un_piano_inferiore()
    {
        using var f = Nuova();
        var s = await f.CreaStudenteAsync("a@test.it", Piano.Base);
        await f.PreparaLezioneAsync("3.1", true); // Avanzato
        var client = await HttpHelpers.ClientLoggatoAsync(f, "a@test.it");
        Assert.Contains("data-lock", await (await client.GetAsync("/lezione/3.1")).Content.ReadAsStringAsync());

        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", Webhook.Sessione("cs_1", "A@test.it", "Avanzato"));

        Assert.Equal(Piano.Avanzato, (await f.WithDbAsync((db, _) => db.Users.AsNoTracking().SingleAsync(u => u.Id == s.Id))).Piano);
        Assert.Equal(1, await f.WithDbAsync((db, _) => db.Users.CountAsync())); // nessun duplicato
        var mail = Assert.Single(f.Mail.Sent.Where(m => m.Subject.Contains("piano è stato aggiornato")));
        Assert.Single(Conferme(f));
        Assert.True(await f.WithDbAsync((db, _) => db.Eventi.AnyAsync(e => e.Tipo == TipoEvento.PianoCambiato && e.StudenteId == s.Id)));
        // l'effetto è immediato anche con la cache di 30 secondi
        Assert.Contains("data-player", await (await client.GetAsync("/lezione/3.1")).Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData(Piano.Pro, "Base")]
    [InlineData(Piano.Avanzato, "Avanzato")]
    [InlineData(Piano.Pro, "Avanzato")]
    public async Task Mai_downgrade_se_il_piano_e_uguale_o_superiore_si_segnala_in_admin(Piano attuale, string pagato)
    {
        using var f = Nuova();
        var s = await f.CreaStudenteAsync("a@test.it", attuale);
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", Webhook.Sessione("cs_1", "a@test.it", pagato));

        Assert.Equal(attuale, (await f.WithDbAsync((db, _) => db.Users.AsNoTracking().SingleAsync(u => u.Id == s.Id))).Piano);
        var p = await f.WithDbAsync((db, _) => db.Pagamenti.AsNoTracking().SingleAsync());
        Assert.Equal(StatoPagamento.Pagato, p.Stato);
        Assert.True(p.DaRivedere);
        Assert.Empty(Inviti(f));
        Assert.Empty(f.Mail.Sent.Where(m => m.Subject.Contains("piano è stato aggiornato")));
        Assert.Single(Conferme(f));                          // ha pagato: la conferma parte comunque
    }

    [Fact]
    public async Task Studente_sospeso_che_paga_resta_sospeso_e_si_segnala()
    {
        using var f = Nuova();
        var s = await f.CreaStudenteAsync("a@test.it", Piano.Base, StatoStudente.Sospeso);
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", Webhook.Sessione("cs_1", "a@test.it", "Pro"));
        var dopo = await f.WithDbAsync((db, _) => db.Users.AsNoTracking().SingleAsync(u => u.Id == s.Id));
        Assert.Equal(StatoStudente.Sospeso, dopo.Stato);
        Assert.Equal(Piano.Base, dopo.Piano);
        Assert.True((await f.WithDbAsync((db, _) => db.Pagamenti.AsNoTracking().SingleAsync())).DaRivedere);
    }

    [Fact]
    public async Task Piano_non_riconosciuto_nei_metadata_non_attiva_nulla_e_si_segnala()
    {
        using var f = Nuova();
        var (r, _) = await ConsegnaAsync(f, "evt_1", "checkout.session.completed", Webhook.Sessione("cs_1", "a@test.it", "Platino"));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(0, await f.WithDbAsync((db, _) => db.Users.CountAsync()));
        var p = await f.WithDbAsync((db, _) => db.Pagamenti.AsNoTracking().SingleAsync());
        Assert.Equal(StatoPagamento.Pagato, p.Stato);
        Assert.True(p.DaRivedere);
        Assert.Empty(f.Mail.Sent);
    }

    // ---------- pagamento differito (Klarna, bonifici) ----------

    [Fact]
    public async Task Pagamento_non_ancora_confermato_non_attiva_l_accesso_finche_non_arriva_il_succeeded()
    {
        using var f = Nuova();
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", Webhook.Sessione("cs_1", "a@test.it", "Base", pagamento: "unpaid"));
        Assert.Equal(0, await f.WithDbAsync((db, _) => db.Users.CountAsync()));
        Assert.Empty(f.Mail.Sent);
        Assert.Equal(StatoPagamento.InAttesa, (await f.WithDbAsync((db, _) => db.Pagamenti.AsNoTracking().SingleAsync())).Stato);

        await ConsegnaAsync(f, "evt_2", "checkout.session.async_payment_succeeded", Webhook.Sessione("cs_1", "a@test.it", "Base", pagamento: "paid"));
        Assert.Equal(1, await f.WithDbAsync((db, _) => db.Users.CountAsync()));
        Assert.Single(Inviti(f));
        Assert.Single(Conferme(f));
        Assert.Equal(StatoPagamento.Pagato, (await f.WithDbAsync((db, _) => db.Pagamenti.AsNoTracking().SingleAsync())).Stato);
    }

    [Fact]
    public async Task Pagamento_differito_fallito_non_crea_nulla_e_si_segnala()
    {
        using var f = Nuova();
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", Webhook.Sessione("cs_1", "a@test.it", "Base", pagamento: "unpaid"));
        await ConsegnaAsync(f, "evt_2", "checkout.session.async_payment_failed", Webhook.Sessione("cs_1", "a@test.it", "Base", pagamento: "unpaid"));
        Assert.Equal(0, await f.WithDbAsync((db, _) => db.Users.CountAsync()));
        Assert.Empty(f.Mail.Sent);
        var p = await f.WithDbAsync((db, _) => db.Pagamenti.AsNoTracking().SingleAsync());
        Assert.Equal(StatoPagamento.Fallito, p.Stato);
        Assert.True(p.DaRivedere);
    }

    // ---------- rimborsi e contestazioni ----------

    [Fact]
    public async Task Rimborso_si_segnala_in_admin_e_NON_sospende_l_accesso()
    {
        using var f = Nuova();
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", Webhook.Sessione("cs_1", "a@test.it", "Base", paymentIntent: "pi_77"));
        var studente = await f.WithDbAsync((db, _) => db.Users.AsNoTracking().SingleAsync());
        // lo studente ha già scelto la password e sta usando il corso
        await f.WithDbAsync(async (db, sp) =>
        {
            var users = sp.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<Studente>>();
            var u = await users.FindByIdAsync(studente.Id.ToString());
            u!.EmailConfirmed = true;
            await users.UpdateAsync(u);
            await users.AddPasswordAsync(u, CorsoWebApplicationFactory.Password);
        });
        var client = await HttpHelpers.ClientLoggatoAsync(f, "a@test.it");

        var (r, _) = await ConsegnaAsync(f, "evt_2", "charge.refunded", Webhook.Charge("pi_77"));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);

        var p = await f.WithDbAsync((db, _) => db.Pagamenti.AsNoTracking().SingleAsync());
        Assert.Equal(StatoPagamento.Rimborsato, p.Stato);
        Assert.Equal(99900, p.ImportoRimborsatoCentesimi);
        Assert.True(p.DaRivedere);
        Assert.Contains("sospendere", p.Nota);

        var dopo = await f.WithDbAsync((db, _) => db.Users.AsNoTracking().SingleAsync());
        Assert.Equal(StatoStudente.Attivo, dopo.Stato);     // accesso intatto
        Assert.Equal(Piano.Base, dopo.Piano);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/")).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await HttpHelpers.LoginAsync(f.NewClient(), "a@test.it", CorsoWebApplicationFactory.Password)).StatusCode);
        Assert.True(await f.WithDbAsync((db, _) => db.Eventi.AnyAsync(e => e.Tipo == TipoEvento.PagamentoRimborsato)));
    }

    [Fact]
    public async Task Rimborso_parziale_resta_pagato_ma_si_segnala()
    {
        using var f = Nuova();
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", Webhook.Sessione("cs_1", "a@test.it", "Base", paymentIntent: "pi_77"));
        await ConsegnaAsync(f, "evt_2", "charge.refunded", Webhook.Charge("pi_77", rimborsato: 10000));
        var p = await f.WithDbAsync((db, _) => db.Pagamenti.AsNoTracking().SingleAsync());
        Assert.Equal(StatoPagamento.Pagato, p.Stato);
        Assert.Equal(10000, p.ImportoRimborsatoCentesimi);
        Assert.True(p.DaRivedere);
    }

    [Fact]
    public async Task Contestazione_si_segnala_e_non_tocca_l_accesso()
    {
        using var f = Nuova();
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", Webhook.Sessione("cs_1", "a@test.it", "Base", paymentIntent: "pi_77"));
        await ConsegnaAsync(f, "evt_2", "charge.dispute.created", Webhook.Dispute("pi_77"));
        var p = await f.WithDbAsync((db, _) => db.Pagamenti.AsNoTracking().SingleAsync());
        Assert.Equal(StatoPagamento.Contestato, p.Stato);
        Assert.True(p.DaRivedere);
        Assert.Equal(StatoStudente.Attivo, (await f.WithDbAsync((db, _) => db.Users.AsNoTracking().SingleAsync())).Stato);
    }

    [Fact]
    public async Task Rimborsi_e_contestazioni_di_pagamenti_non_nostri_si_ignorano()
    {
        using var f = Nuova();
        var (r1, _) = await ConsegnaAsync(f, "evt_1", "charge.refunded", Webhook.Charge("pi_di_academy"));
        var (r2, _) = await ConsegnaAsync(f, "evt_2", "charge.dispute.created", Webhook.Dispute("pi_di_academy"));
        Assert.Equal(HttpStatusCode.OK, r1.StatusCode);
        Assert.Equal(HttpStatusCode.OK, r2.StatusCode);
        Assert.Equal(0, await f.WithDbAsync((db, _) => db.StripeEventi.CountAsync()));
        Assert.Equal(0, await f.WithDbAsync((db, _) => db.Pagamenti.CountAsync()));
    }

    // ---------- l'endpoint è davvero anonimo ----------

    [Fact]
    public async Task Il_webhook_non_chiede_login_ne_antiforgery_e_non_fa_redirect()
    {
        using var f = Nuova();
        var r = await Webhook.InviaAsync(f.NewClient(), Webhook.Evento("evt_1", "ping", "{}"));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Null(r.Headers.Location);
    }
}
