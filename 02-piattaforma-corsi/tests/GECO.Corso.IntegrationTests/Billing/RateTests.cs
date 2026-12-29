using System.Net;
using GECO.Corso.Domain.Entities;
using GECO.Corso.Domain.Enums;
using GECO.Corso.IntegrationTests.Infrastructure;
using GECO.Corso.Web.Billing;
using GECO.Corso.Web.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using GECO.Corso.Infrastructure;
using GECO.Corso.Infrastructure.Video;

namespace GECO.Corso.IntegrationTests.Billing;

/// <summary>Piano del corso pagato a rate mensili (abbonamento Stripe): prezzi, link, checkout, rate pagate, rate saltate, sospensione.</summary>
public class RateTests
{
    private const string Chiave = "una-chiave-di-prova-lunga-almeno-trentadue-caratteri-0123";
    private static CorsoWebApplicationFactory Nuova() { var f = new CorsoWebApplicationFactory { StripeAbilitato = true }; _ = f.NewClient(); return f; }

    private static Listino ListinoEur() => new(new Dictionary<Piano, PrezzoPiano>
    {
        [Piano.Base] = new(99900, "eur"), [Piano.Avanzato] = new(149900, "eur"), [Piano.Pro] = new(199900, "eur"),
    });
    private static readonly ConsulenzaOptions Cons = new();
    private static OrdineLink Rate(Piano p, int rate, long rata, string? email = null, string? nota = null) => new(TipoOrdine.Rate, p, null, 0, email, nota, rate, rata);

    // ================================================================== prezzi

    [Fact]
    public void Il_totale_e_rata_per_numero_di_rate_e_si_confronta_con_il_listino()
    {
        var r = OrdineCalcolo.Calcola(Rate(Piano.Avanzato, 12, 13000), ListinoEur(), Cons);
        Assert.True(r.Ok, r.Errore);
        Assert.Equal((12, 13000, 156000), (r.Rate, r.Rata, r.Totale));
        Assert.Equal(149900, r.Listino);
        Assert.Equal(0, r.Sconto);
        Assert.Equal("Italian AI Specialist: piano Avanzato, 12 rate da 130 €", r.Descrizione);
    }

    [Theory]
    [InlineData(1, 10000)]      // una rata sola non è un pagamento a rate
    [InlineData(25, 10000)]     // oltre il massimo
    [InlineData(12, 0)]         // rata zero
    [InlineData(12, 49)]        // sotto il minimo di Stripe
    public void Rate_o_importo_fuori_misura_sono_rifiutati(int rate, long rata)
        => Assert.False(OrdineCalcolo.Calcola(Rate(Piano.Base, rate, rata), ListinoEur(), Cons).Ok);

    [Fact]
    public void Le_rate_non_si_calcolano_senza_il_piano()
        => Assert.False(OrdineCalcolo.Calcola(new OrdineLink(TipoOrdine.Rate, null, null, 0, null, null, 12, 10000), ListinoEur(), Cons).Ok);

    [Fact]
    public void Senza_il_prezzo_su_Stripe_le_rate_si_calcolano_lo_stesso_ma_senza_confronto()
    {
        var r = OrdineCalcolo.Calcola(Rate(Piano.Pro, 6, 20000), null, Cons);
        Assert.True(r.Ok, r.Errore);
        Assert.Equal((120000, 0), (r.Totale, r.Listino));
    }

    // ================================================================== link firmato

    private static LinkFirmatoService Servizio(FakeTimeProvider? t = null)
        => new(Options.Create(new VideoTokenOptions { Key = Chiave }), t ?? new FakeTimeProvider(new DateTimeOffset(2026, 11, 26, 10, 0, 0, TimeSpan.Zero)));

    [Fact]
    public void Il_link_a_rate_si_firma_e_non_si_puo_modificare()
    {
        var s = Servizio();
        var ordine = Rate(Piano.Avanzato, 12, 13000, "a@b.it", "amico");
        var token = s.Crea(ordine, TimeSpan.FromDays(7));
        Assert.Equal(ordine, s.Verifica(token));

        // stessa firma, dati di un altro ordine (rata più bassa): non vale
        var altro = s.Crea(Rate(Piano.Avanzato, 12, 100, "a@b.it", "amico"), TimeSpan.FromDays(7)).Split('.');
        Assert.Null(s.Verifica(token.Split('.')[0] + "." + altro[1]));
        // un link a rate non si trasforma in solo corso
        var solo = s.Crea(new OrdineLink(TipoOrdine.Corso, Piano.Avanzato, null, 0, "a@b.it", "amico"), TimeSpan.FromDays(7)).Split('.');
        Assert.Null(s.Verifica(token.Split('.')[0] + "." + solo[1]));
    }

    // ================================================================== checkout

    private static Dictionary<string, string> Sessione(CorsoWebApplicationFactory f) => f.StripeHttp.Richieste.Single(r => r.Path == "/v1/checkout/sessions").Form;
    private static string Codice(CorsoWebApplicationFactory f, OrdineLink o) => f.Services.GetRequiredService<LinkFirmatoService>().Crea(o, TimeSpan.FromDays(7));

    [Fact]
    public async Task Il_link_a_rate_apre_un_abbonamento_mensile_con_l_importo_scelto()
    {
        using var f = Nuova();
        var r = await f.NewClient().GetAsync("/ordine/" + Codice(f, Rate(Piano.Avanzato, 12, 13000, "cliente@azienda.it", "amico")));
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.StartsWith("https://checkout.stripe.com/", r.Headers.Location!.ToString());

        var s = Sessione(f);
        Assert.Equal("subscription", s["mode"]);
        Assert.Equal("13000", s["line_items[0][price_data][unit_amount]"]);
        Assert.Equal("month", s["line_items[0][price_data][recurring][interval]"]);
        Assert.Equal("1", s["line_items[0][price_data][recurring][interval_count]"]);
        Assert.Equal("eur", s["line_items[0][price_data][currency]"]);
        Assert.Equal("cliente@azienda.it", s["customer_email"]);
        Assert.Equal("rate", s["metadata[tipo]"]);
        Assert.Equal("Avanzato", s["metadata[piano]"]);
        Assert.Equal("12", s["metadata[rate]"]);
        Assert.Equal("13000", s["metadata[rata]"]);
        Assert.Equal("12", s["subscription_data[metadata][rate]"]);                 // l'abbonamento porta con sé gli stessi dati
        Assert.Contains("tipo=rate", s["success_url"]);
        // in abbonamento questi parametri non sono ammessi da Stripe: se ci fossero, il pagamento fallirebbe
        Assert.False(s.ContainsKey("customer_creation"));
        Assert.False(s.Keys.Any(k => k.StartsWith("payment_intent_data")));
        Assert.DoesNotContain(f.StripeHttp.Richieste, x => x.Path == "/v1/coupons");  // niente sconto sulle rate
        Assert.Contains("12 mesi", s["custom_text[submit][message]"]);
        Assert.Contains("perdi il diritto di recesso", s["custom_text[submit][message]"]);
        Assert.Equal("required", s["billing_address_collection"]);
    }

    [Fact]
    public async Task Rate_non_valide_firmate_comunque_non_aprono_nessun_pagamento()
    {
        using var f = Nuova();
        var r = await f.NewClient().GetAsync("/ordine/" + Codice(f, Rate(Piano.Base, 12, 10))); // 0,10 a rata: sotto il minimo
        Assert.Equal("/acquista?esito=errore", r.Headers.Location!.ToString());
        Assert.Empty(f.StripeHttp.Richieste.Where(x => x.Path == "/v1/checkout/sessions"));
    }

    // ================================================================== webhook

    private static string SessioneRate(string id, string email, string sub = "sub_1", int rate = 12, long rata = 13000, string piano = "Avanzato", string pagamento = "paid")
        => "{\"id\":\"" + id + "\",\"object\":\"checkout.session\",\"mode\":\"subscription\",\"amount_total\":" + rata + ",\"currency\":\"eur\","
         + "\"customer\":\"cus_1\",\"subscription\":\"" + sub + "\",\"customer_details\":{\"email\":\"" + email + "\",\"name\":\"Mario Rossi\"},"
         + "\"metadata\":{\"app\":\"corso\",\"tipo\":\"rate\",\"piano\":\"" + piano + "\",\"rate\":\"" + rate + "\",\"rata\":\"" + rata + "\",\"creatoDa\":\"link-firmato\"},"
         + "\"payment_status\":\"" + pagamento + "\",\"status\":\"complete\"}";

    private static string Fattura(string id, string sub, string motivo = "subscription_cycle", long importo = 13000, bool nuovaApi = false)
    {
        var legame = nuovaApi ? "\"parent\":{\"subscription_details\":{\"subscription\":\"" + sub + "\"}}" : "\"subscription\":\"" + sub + "\"";
        return "{\"id\":\"" + id + "\",\"object\":\"invoice\",\"amount_paid\":" + importo + ",\"currency\":\"eur\",\"billing_reason\":\"" + motivo + "\"," + legame + "}";
    }

    private static string Abb(string id, string status) => "{\"id\":\"" + id + "\",\"object\":\"subscription\",\"status\":\"" + status + "\"}";

    private static async Task<HttpStatusCode> ConsegnaAsync(CorsoWebApplicationFactory f, string evt, string tipo, string oggetto)
        => (await Webhook.InviaAsync(f.NewClient(), Webhook.Evento(evt, tipo, oggetto))).StatusCode;

    private static void ImpostaAdmin(CorsoWebApplicationFactory f) => f.Services.GetRequiredService<IOptions<GECO.Corso.Infrastructure.CorsoOptions>>().Value.AdminEmail = "admin@test.it";
    private static List<GECO.Corso.Infrastructure.Mailing.MailMessageData> Per(CorsoWebApplicationFactory f, string inizio) => f.Mail.Sent.Where(m => m.Subject.StartsWith(inizio)).ToList();

    [Fact]
    public async Task La_prima_rata_crea_l_account_l_abbonamento_e_programma_la_fine()
    {
        using var f = Nuova();
        ImpostaAdmin(f);
        Assert.Equal(HttpStatusCode.OK, await ConsegnaAsync(f, "evt_1", "checkout.session.completed", SessioneRate("cs_r", "nuovo@cliente.it")));

        var u = await f.WithDbAsync((db, _) => db.Users.AsNoTracking().SingleAsync(x => x.Email == "nuovo@cliente.it"));
        Assert.Equal(Piano.Avanzato, u.Piano);
        Assert.Equal(StatoStudente.Attivo, u.Stato);

        var ab = await f.WithDbAsync((db, _) => db.Abbonamenti.AsNoTracking().SingleAsync());
        Assert.Equal(("sub_1", 12, 13000L, 1, StatoAbbonamento.InCorso, u.Id), (ab.StripeSubscriptionId, ab.RateTotali, ab.RataCentesimi, ab.RatePagate, ab.Stato, ab.StudenteId!.Value));

        var p = await f.WithDbAsync((db, _) => db.Pagamenti.AsNoTracking().SingleAsync());
        Assert.Equal((TipoPagamento.Rate, 1, 12, 13000L), (p.Tipo, p.RataNumero!.Value, p.RateTotali!.Value, p.ImportoCentesimi));
        Assert.Equal(StatoPagamento.Pagato, p.Stato);

        Assert.Equal(("sub_1", 12), Assert.Single(f.Abbonamenti.Programmati));          // la fine dopo 12 rate è programmata
        Assert.Single(Per(f, "Il tuo accesso"));
        var conferma = Assert.Single(Per(f, "Conferma del tuo ordine"));
        Assert.Contains("12 rate mensili da 130 €", conferma.Text);
        Assert.Contains("Le altre 11 rate", conferma.Text);
        Assert.Contains("12 rate mensili", Assert.Single(Per(f, "Nuovo ordine")).Subject);
    }

    [Fact]
    public async Task Se_Stripe_non_risponde_nulla_viene_creato_e_l_evento_si_puo_ripetere()
    {
        using var f = Nuova();
        f.Abbonamenti.FallisciProgrammazione = true;
        var stato = await ConsegnaAsync(f, "evt_1", "checkout.session.completed", SessioneRate("cs_r", "nuovo@cliente.it"));
        Assert.NotEqual(HttpStatusCode.OK, stato);                                      // Stripe lo riproverà
        Assert.Equal(0, await f.WithDbAsync((db, _) => db.Users.CountAsync(x => x.Email == "nuovo@cliente.it")));
        Assert.Equal(0, await f.WithDbAsync((db, _) => db.Abbonamenti.CountAsync()));
        Assert.Equal(0, await f.WithDbAsync((db, _) => db.StripeEventi.CountAsync()));

        f.Abbonamenti.FallisciProgrammazione = false;                                   // al secondo tentativo va a buon fine
        Assert.Equal(HttpStatusCode.OK, await ConsegnaAsync(f, "evt_1", "checkout.session.completed", SessioneRate("cs_r", "nuovo@cliente.it")));
        Assert.Equal(1, await f.WithDbAsync((db, _) => db.Abbonamenti.CountAsync()));
    }

    [Fact]
    public async Task Le_rate_dei_mesi_dopo_si_registrano_una_volta_sola_e_la_prima_fattura_non_conta_due_volte()
    {
        using var f = Nuova();
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", SessioneRate("cs_r", "a@cliente.it"));
        await ConsegnaAsync(f, "evt_2", "invoice.paid", Fattura("in_1", "sub_1", "subscription_create"));   // la prima: già registrata
        await ConsegnaAsync(f, "evt_3", "invoice.paid", Fattura("in_2", "sub_1"));
        await ConsegnaAsync(f, "evt_3", "invoice.paid", Fattura("in_2", "sub_1"));                           // stessa consegna due volte
        await ConsegnaAsync(f, "evt_4", "invoice.paid", Fattura("in_2", "sub_1"));                           // stessa fattura, altro evento

        var ab = await f.WithDbAsync((db, _) => db.Abbonamenti.AsNoTracking().SingleAsync());
        Assert.Equal(2, ab.RatePagate);
        var rate = await f.WithDbAsync((db, _) => db.Pagamenti.AsNoTracking().OrderBy(x => x.RataNumero).ToListAsync());
        Assert.Equal(new int?[] { 1, 2 }, rate.Select(x => x.RataNumero).ToArray());
        Assert.All(rate, x => Assert.Equal(TipoPagamento.Rate, x.Tipo));
        Assert.Equal(13000, rate[1].ImportoCentesimi);
        Assert.Empty(f.Abbonamenti.Annullati);
    }

    [Fact]
    public async Task Le_fatture_con_il_formato_nuovo_dell_API_si_riconoscono_lo_stesso()
    {
        using var f = Nuova();
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", SessioneRate("cs_r", "a@cliente.it"));
        await ConsegnaAsync(f, "evt_2", "invoice.paid", Fattura("in_2", "sub_1", nuovaApi: true));
        Assert.Equal(2, (await f.WithDbAsync((db, _) => db.Abbonamenti.AsNoTracking().SingleAsync())).RatePagate);
    }

    [Fact]
    public async Task L_ultima_rata_completa_l_abbonamento_lo_annulla_e_l_accesso_resta()
    {
        using var f = Nuova();
        ImpostaAdmin(f);
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", SessioneRate("cs_r", "a@cliente.it", rate: 3));
        await ConsegnaAsync(f, "evt_2", "invoice.paid", Fattura("in_2", "sub_1"));
        Assert.Empty(f.Abbonamenti.Annullati);
        await ConsegnaAsync(f, "evt_3", "invoice.paid", Fattura("in_3", "sub_1"));

        var ab = await f.WithDbAsync((db, _) => db.Abbonamenti.AsNoTracking().SingleAsync());
        Assert.Equal((3, StatoAbbonamento.Completato), (ab.RatePagate, ab.Stato));
        Assert.Equal("sub_1", Assert.Single(f.Abbonamenti.Annullati));                  // rete di sicurezza: nessuna rata in più
        Assert.Single(Per(f, "Rate completate"));

        // Stripe poi comunica la fine dell'abbonamento: è la fine normale, l'accesso non si tocca
        await ConsegnaAsync(f, "evt_4", "customer.subscription.deleted", Abb("sub_1", "canceled"));
        var u = await f.WithDbAsync((db, _) => db.Users.AsNoTracking().SingleAsync(x => x.Email == "a@cliente.it"));
        Assert.Equal(StatoStudente.Attivo, u.Stato);
        Assert.Empty(Per(f, "Pagamento a rate interrotto"));
    }

    [Fact]
    public async Task Una_rata_non_pagata_sospende_subito_l_accesso_e_avvisa_cliente_e_admin()
    {
        using var f = Nuova();
        ImpostaAdmin(f);
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", SessioneRate("cs_r", "a@cliente.it"));
        await ConsegnaAsync(f, "evt_2", "invoice.payment_failed", Fattura("in_2", "sub_1"));

        var ab = await f.WithDbAsync((db, _) => db.Abbonamenti.AsNoTracking().SingleAsync());
        Assert.True(ab.DaRivedere);
        Assert.True(ab.SospesoPerRata);
        Assert.Equal(StatoAbbonamento.InCorso, ab.Stato);                       // l'abbonamento resta: Stripe riprova
        Assert.Equal(StatoStudente.Sospeso, (await f.WithDbAsync((db, _) => db.Users.AsNoTracking().SingleAsync(x => x.Email == "a@cliente.it"))).Stato);
        Assert.Contains("a@cliente.it", Assert.Single(Per(f, "Rata non pagata: accesso sospeso")).To);
        Assert.Single(Per(f, "Rata non pagata: a@cliente.it"));                 // avviso ad Alessandro
    }

    [Fact]
    public async Task Se_l_abbonamento_si_interrompe_prima_della_fine_l_accesso_viene_sospeso_e_il_cliente_avvisato()
    {
        using var f = Nuova();
        ImpostaAdmin(f);
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", SessioneRate("cs_r", "a@cliente.it"));
        await ConsegnaAsync(f, "evt_2", "invoice.paid", Fattura("in_2", "sub_1"));
        await ConsegnaAsync(f, "evt_3", "customer.subscription.deleted", Abb("sub_1", "canceled"));

        var u = await f.WithDbAsync((db, _) => db.Users.AsNoTracking().SingleAsync(x => x.Email == "a@cliente.it"));
        Assert.Equal(StatoStudente.Sospeso, u.Stato);
        var ab = await f.WithDbAsync((db, _) => db.Abbonamenti.AsNoTracking().SingleAsync());
        Assert.Equal((StatoAbbonamento.Interrotto, 2), (ab.Stato, ab.RatePagate));
        Assert.True(ab.DaRivedere);
        Assert.True(await f.WithDbAsync((db, _) => db.Eventi.AnyAsync(e => e.Tipo == TipoEvento.Sospeso && e.StudenteId == u.Id)));
        Assert.Contains("a@cliente.it", Assert.Single(Per(f, "Pagamento a rate interrotto: accesso sospeso")).To);
        Assert.Contains("accesso sospeso", Assert.Single(Per(f, "Pagamento a rate interrotto: a@cliente.it")).Text);

        // un secondo avviso di Stripe non rifà nulla
        await ConsegnaAsync(f, "evt_4", "customer.subscription.deleted", Abb("sub_1", "canceled"));
        Assert.Single(Per(f, "Pagamento a rate interrotto: accesso sospeso"));
    }

    [Fact]
    public async Task Anche_uno_stato_unpaid_sospende_l_accesso()
    {
        using var f = Nuova();
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", SessioneRate("cs_r", "a@cliente.it"));
        await ConsegnaAsync(f, "evt_2", "customer.subscription.updated", Abb("sub_1", "active"));    // altro aggiornamento: ignorato
        Assert.Equal(StatoStudente.Attivo, (await f.WithDbAsync((db, _) => db.Users.AsNoTracking().SingleAsync(x => x.Email == "a@cliente.it"))).Stato);
        await ConsegnaAsync(f, "evt_3", "customer.subscription.updated", Abb("sub_1", "unpaid"));
        Assert.Equal(StatoStudente.Sospeso, (await f.WithDbAsync((db, _) => db.Users.AsNoTracking().SingleAsync(x => x.Email == "a@cliente.it"))).Stato);
    }

    [Fact]
    public async Task Abbonamenti_e_fatture_che_non_sono_nostri_si_ignorano()
    {
        using var f = Nuova();
        Assert.Equal(HttpStatusCode.OK, await ConsegnaAsync(f, "evt_1", "invoice.paid", Fattura("in_9", "sub_di_un_altra_app")));
        Assert.Equal(HttpStatusCode.OK, await ConsegnaAsync(f, "evt_2", "customer.subscription.deleted", Abb("sub_di_un_altra_app", "canceled")));
        Assert.Equal(0, await f.WithDbAsync((db, _) => db.Pagamenti.CountAsync()));
        Assert.Equal(0, await f.WithDbAsync((db, _) => db.Abbonamenti.CountAsync()));
        Assert.Empty(f.Mail.Sent);
    }

    [Fact]
    public async Task Chi_ha_gia_un_account_passa_di_piano_pagando_a_rate()
    {
        using var f = Nuova();
        var s = await f.CreaStudenteAsync("esiste@test.it", Piano.Base);
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", SessioneRate("cs_r", "esiste@test.it"));
        Assert.Equal(Piano.Avanzato, (await f.WithDbAsync((db, _) => db.Users.AsNoTracking().SingleAsync(u => u.Id == s.Id))).Piano);
        Assert.Equal(s.Id, (await f.WithDbAsync((db, _) => db.Abbonamenti.AsNoTracking().SingleAsync())).StudenteId);
    }

    // ================================================================== admin

    [Fact]
    public async Task Nell_elenco_la_rata_si_legge_come_rata_n_di_totale_e_gli_abbonamenti_hanno_la_loro_tabella()
    {
        using var f = Nuova();
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", SessioneRate("cs_r", "a@cliente.it"));
        await ConsegnaAsync(f, "evt_2", "invoice.paid", Fattura("in_2", "sub_1"));
        var admin = f.Services.GetRequiredService<AdminService>();
        Assert.Equal(new[] { "Piano Avanzato, rata 1/12", "Piano Avanzato, rata 2/12" }, (await admin.ListaPagamentiAsync()).OrderBy(r => r.RataNumero).Select(r => r.Cosa).ToArray());
        var riga = Assert.Single(await admin.ListaAbbonamentiAsync());
        Assert.Equal((2, 12), (riga.RatePagate, riga.RateTotali));

        await f.CreaStudenteAsync("admin@test.it", Piano.Pro, admin: true);
        using var c = await HttpHelpers.ClientLoggatoAsync(f, "admin@test.it");
        var html = WebUtility.HtmlDecode(await (await c.GetAsync("/admin/pagamenti")).Content.ReadAsStringAsync());
        Assert.Contains("Pagamento a rate mensili", html);                              // la casella nel costruttore
        Assert.Contains("Pagamenti a rate", html);                                      // la tabella
        Assert.Contains("2 di 12", html);
        var csv = await admin.PagamentiCsvAsync();
        Assert.Contains("Piano Avanzato, rata 2/12", csv);
    }

    [Fact]
    public async Task La_pagina_di_ritorno_e_i_termini_parlano_delle_rate()
    {
        using var f = Nuova();
        var ritorno = WebUtility.HtmlDecode(await (await f.NewClient().GetAsync("/pagamento/ricevuto?tipo=rate")).Content.ReadAsStringAsync());
        Assert.Contains("Prima rata pagata", ritorno);
        var termini = WebUtility.HtmlDecode(await (await f.NewClient().GetAsync("/termini")).Content.ReadAsStringAsync());
        Assert.Contains("Pagamento a rate", termini);
        Assert.Contains("l'accesso al corso viene sospeso e si riattiva da solo", termini);
        Assert.Contains("Puoi saldare in anticipo", termini);
    }
}
