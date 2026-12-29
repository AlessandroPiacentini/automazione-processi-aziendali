using System.Net;
using GECO.Corso.Domain.Entities;
using GECO.Corso.Domain.Enums;
using GECO.Corso.Infrastructure;
using GECO.Corso.Infrastructure.Video;
using GECO.Corso.IntegrationTests.Infrastructure;
using GECO.Corso.Web.Billing;
using GECO.Corso.Web.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace GECO.Corso.IntegrationTests.Billing;

/// <summary>Sconto in euro sui link di vendita e consulenze a 199 euro l'ora: prezzi, link firmati, pagamento, webhook, conferme.</summary>
public class OrdiniEConsulenzeTests
{
    private const string Chiave = "una-chiave-di-prova-lunga-almeno-trentadue-caratteri-0123";

    private static CorsoWebApplicationFactory Nuova(bool stripe = true)
    {
        var f = new CorsoWebApplicationFactory { StripeAbilitato = stripe };
        _ = f.NewClient();
        return f;
    }

    private static Listino ListinoEur() => new(new Dictionary<Piano, PrezzoPiano>
    {
        [Piano.Base] = new(99900, "eur"), [Piano.Avanzato] = new(149900, "eur"), [Piano.Pro] = new(199900, "eur"),
    });

    private static readonly ConsulenzaOptions Cons = new();

    private static OrdineLink Corso(Piano p, long sconto = 0, string? email = null, string? nota = null) => new(TipoOrdine.Corso, p, null, sconto, email, nota);
    private static OrdineLink Consul(decimal ore, long sconto = 0, string? email = null, string? nota = null) => new(TipoOrdine.Consulenza, null, ore, sconto, email, nota);

    // ================================================================== prezzi e sconti

    [Theory]
    [InlineData("0.5", 9950)]
    [InlineData("1", 19900)]
    [InlineData("1.5", 29850)]
    [InlineData("2.5", 49750)]
    [InlineData("20", 398000)]
    public void La_consulenza_costa_199_euro_all_ora_anche_a_mezze_ore(string ore, long atteso)
    {
        var r = OrdineCalcolo.Calcola(Consul(decimal.Parse(ore, System.Globalization.CultureInfo.InvariantCulture)), null, Cons);
        Assert.True(r.Ok, r.Errore);
        Assert.Equal(atteso, r.Listino);
        Assert.Equal(atteso, r.Totale);
        Assert.Equal(0, r.Sconto);
        Assert.Equal("eur", r.Valuta);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("0.25")]
    [InlineData("1.3")]
    [InlineData("20.5")]
    [InlineData("21")]
    [InlineData("-1")]
    public void Le_ore_fuori_misura_o_non_a_mezz_ora_sono_rifiutate(string ore)
    {
        var r = OrdineCalcolo.Calcola(Consul(decimal.Parse(ore, System.Globalization.CultureInfo.InvariantCulture)), null, Cons);
        Assert.False(r.Ok);
        Assert.Contains("ore", r.Errore);
    }

    [Fact]
    public void Senza_ore_la_consulenza_non_si_calcola()
        => Assert.False(OrdineCalcolo.Calcola(new OrdineLink(TipoOrdine.Consulenza, null, null, 0, null, null), null, Cons).Ok);

    [Fact]
    public void Lo_sconto_in_euro_si_toglie_dal_listino_del_piano()
    {
        var r = OrdineCalcolo.Calcola(Corso(Piano.Avanzato, 10000), ListinoEur(), Cons);
        Assert.True(r.Ok, r.Errore);
        Assert.Equal((149900, 10000, 139900), (r.Listino, r.Sconto, r.Totale));
        Assert.Equal("Italian AI Specialist: piano Avanzato", r.Descrizione);
    }

    [Fact]
    public void Lo_sconto_vale_anche_per_la_consulenza()
    {
        var r = OrdineCalcolo.Calcola(Consul(3, 5000), null, Cons);
        Assert.Equal((59700, 5000, 54700), (r.Listino, r.Sconto, r.Totale));
        Assert.Equal("Consulenza con Alessandro Piacentini: 3 ore", r.Descrizione);
    }

    [Theory]
    [InlineData(99900)]        // uguale al prezzo: il pagamento sarebbe gratis
    [InlineData(150000)]       // oltre il prezzo
    [InlineData(99860)]        // il totale scenderebbe sotto il minimo di Stripe (0,50)
    [InlineData(-1)]
    public void Uno_sconto_che_azzera_o_supera_il_prezzo_non_produce_un_pagamento(long sconto)
    {
        var r = OrdineCalcolo.Calcola(Corso(Piano.Base, sconto), ListinoEur(), Cons);
        Assert.False(r.Ok);
        Assert.NotNull(r.Errore);
    }

    [Fact]
    public void Senza_il_prezzo_su_Stripe_il_piano_non_si_calcola_e_non_si_inventa_nulla()
    {
        var r = OrdineCalcolo.Calcola(Corso(Piano.Pro), null, Cons);
        Assert.False(r.Ok);
        Assert.Contains("Stripe", r.Errore);
    }

    [Theory]
    [InlineData("100", 10000)]
    [InlineData("100,50", 10050)]
    [InlineData("100.50", 10050)]
    [InlineData("1.234,50", 123450)]
    [InlineData(" 49,5 € ", 4950)]
    [InlineData("", 0)]
    [InlineData(null, 0)]
    public void L_importo_in_euro_si_legge_all_italiana_e_all_inglese(string? testo, long atteso)
        => Assert.Equal(atteso, OrdineCalcolo.ParseEuro(testo));

    [Theory]
    [InlineData("abc")]
    [InlineData("-5")]
    [InlineData("100001")]
    [InlineData("1,2,3")]
    public void Un_importo_non_valido_non_si_interpreta(string testo) => Assert.Null(OrdineCalcolo.ParseEuro(testo));

    [Theory]
    [InlineData("1", "1")]
    [InlineData("1,5", "1.5")]
    [InlineData("2.5", "2.5")]
    public void Le_ore_si_leggono_con_virgola_o_punto(string testo, string atteso)
        => Assert.Equal(decimal.Parse(atteso, System.Globalization.CultureInfo.InvariantCulture), OrdineCalcolo.ParseOre(testo));

    [Theory]
    [InlineData("1", "1 ora")]
    [InlineData("1.5", "1,5 ore")]
    [InlineData("2", "2 ore")]
    public void Le_ore_si_scrivono_in_italiano(string ore, string atteso)
        => Assert.Equal(atteso, OrdineCalcolo.Ore(decimal.Parse(ore, System.Globalization.CultureInfo.InvariantCulture)));

    // ================================================================== link firmato

    private static LinkFirmatoService Servizio(string chiave = Chiave, FakeTimeProvider? tempo = null)
        => new(Options.Create(new VideoTokenOptions { Key = chiave }), tempo ?? new FakeTimeProvider(new DateTimeOffset(2026, 11, 25, 10, 0, 0, TimeSpan.Zero)));

    [Fact]
    public void Il_link_firmato_riporta_tutto_cio_che_e_stato_firmato()
    {
        var s = Servizio();
        var corso = s.Verifica(s.Crea(Corso(Piano.Avanzato, 10000, "cliente@azienda.it", "amico di Luca"), TimeSpan.FromDays(7)));
        Assert.Equal(new OrdineLink(TipoOrdine.Corso, Piano.Avanzato, null, 10000, "cliente@azienda.it", "amico di Luca"), corso);

        var cons = s.Verifica(s.Crea(Consul(2.5m, 5000), TimeSpan.FromDays(1)));
        Assert.Equal(new OrdineLink(TipoOrdine.Consulenza, null, 2.5m, 5000, null, null), cons);
    }

    [Fact]
    public void Cambiare_anche_un_solo_carattere_rende_il_link_non_valido()
    {
        var s = Servizio();
        var token = s.Crea(Corso(Piano.Avanzato, 10000), TimeSpan.FromDays(7));
        Assert.NotNull(s.Verifica(token));

        for (var i = 0; i < token.Length; i += 7)                                  // un carattere diverso in vari punti
        {
            var cambiato = token.ToCharArray();
            cambiato[i] = cambiato[i] == 'A' ? 'B' : 'A';
            if (new string(cambiato) == token) continue;
            Assert.Null(s.Verifica(new string(cambiato)));
        }
    }

    [Fact]
    public void Non_si_puo_riusare_la_firma_di_un_altro_ordine_per_avere_uno_sconto_maggiore()
    {
        var s = Servizio();
        var senza = s.Crea(Corso(Piano.Avanzato, 0), TimeSpan.FromDays(7)).Split('.');
        var con = s.Crea(Corso(Piano.Avanzato, 50000), TimeSpan.FromDays(7)).Split('.');
        Assert.Null(s.Verifica(con[0] + "." + senza[1]));             // dati con sconto, firma di quello senza
        Assert.Null(s.Verifica(senza[0] + "." + con[1]));
    }

    [Fact]
    public void Un_codice_firmato_con_un_altra_chiave_non_vale()
    {
        var token = Servizio().Crea(Corso(Piano.Base, 0), TimeSpan.FromDays(7));
        Assert.Null(Servizio("un-altra-chiave-lunga-almeno-trentadue-caratteri-9876").Verifica(token));
    }

    [Fact]
    public void Un_codice_dei_video_non_si_scambia_con_un_link_di_vendita()
    {
        var video = new VideoTokenService(Options.Create(new VideoTokenOptions { Key = Chiave }), new FakeTimeProvider(DateTimeOffset.UtcNow)).Create(Guid.NewGuid(), Guid.NewGuid());
        Assert.Null(Servizio().Verifica(video));
    }

    [Fact]
    public void Il_link_scade_nel_momento_scelto()
    {
        var tempo = new FakeTimeProvider(new DateTimeOffset(2026, 11, 25, 10, 0, 0, TimeSpan.Zero));
        var s = Servizio(tempo: tempo);
        var token = s.Crea(Consul(1), TimeSpan.FromDays(7));

        tempo.Advance(TimeSpan.FromDays(7) - TimeSpan.FromMinutes(1));
        Assert.NotNull(s.Verifica(token));
        tempo.Advance(TimeSpan.FromMinutes(2));
        Assert.Null(s.Verifica(token));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("non-un-codice")]
    [InlineData("a.b.c")]
    [InlineData("....")]
    [InlineData("%%%.%%%")]
    public void Un_codice_illeggibile_non_provoca_errori(string? token) => Assert.Null(Servizio().Verifica(token));

    [Fact]
    public void Un_codice_enorme_si_scarta_subito()
        => Assert.Null(Servizio().Verifica(new string('A', 5000) + "." + new string('B', 50)));

    [Fact]
    public void Una_chiave_corta_ferma_l_avvio_invece_di_firmare_male()
        => Assert.Throws<InvalidOperationException>(() => Servizio("troppo-corta"));

    // ================================================================== /ordine/{codice}

    private static Dictionary<string, string> Sessione(CorsoWebApplicationFactory f)
        => f.StripeHttp.Richieste.Single(r => r.Path == "/v1/checkout/sessions").Form;

    private static string Codice(CorsoWebApplicationFactory f, OrdineLink o, TimeSpan? validita = null)
        => f.Services.GetRequiredService<LinkFirmatoService>().Crea(o, validita ?? TimeSpan.FromDays(7));

    [Fact]
    public async Task Il_link_con_sconto_porta_a_Stripe_con_una_riga_sconto_in_euro()
    {
        using var f = Nuova();
        var r = await f.NewClient().GetAsync("/ordine/" + Codice(f, Corso(Piano.Avanzato, 10000, "cliente@azienda.it", "amico")));

        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.StartsWith("https://checkout.stripe.com/", r.Headers.Location!.ToString());

        var coupon = f.StripeHttp.Richieste.Single(x => x.Path == "/v1/coupons").Form;
        Assert.Equal("10000", coupon["amount_off"]);               // sconto in euro, non in percentuale
        Assert.Equal("eur", coupon["currency"]);
        Assert.Equal("once", coupon["duration"]);
        Assert.Equal("1", coupon["max_redemptions"]);               // uso singolo
        Assert.Equal("Sconto", coupon["name"]);                     // è così che lo vede il cliente

        var s = Sessione(f);
        Assert.Equal("coupon_test_finto", s["discounts[0][coupon]"]);
        Assert.Equal("price_lk_corso_avanzato", s["line_items[0][price]"]);   // il prezzo di listino resta quello di Stripe
        Assert.Equal("cliente@azienda.it", s["customer_email"]);
        Assert.Equal("payment", s["mode"]);
        Assert.Equal("corso", s["metadata[tipo]"]);
        Assert.Equal("Avanzato", s["metadata[piano]"]);
        Assert.Equal("149900", s["metadata[listino]"]);
        Assert.Equal("10000", s["metadata[sconto]"]);
        Assert.Equal("amico", s["metadata[nota]"]);
        Assert.Equal("link-firmato", s["metadata[creatoDa]"]);
        Assert.Contains("tipo=corso", s["success_url"]);
    }

    [Fact]
    public async Task Senza_sconto_non_si_crea_nessun_coupon()
    {
        using var f = Nuova();
        await f.NewClient().GetAsync("/ordine/" + Codice(f, Corso(Piano.Base)));

        Assert.DoesNotContain(f.StripeHttp.Richieste, x => x.Path == "/v1/coupons");
        var s = Sessione(f);
        Assert.False(s.Keys.Any(k => k.StartsWith("discounts")));
        Assert.Equal("0", s["metadata[sconto]"]);
        Assert.False(s.ContainsKey("customer_email"));
    }

    [Fact]
    public async Task La_consulenza_e_una_riga_con_le_ore_e_il_totale_giusto()
    {
        using var f = Nuova();
        var r = await f.NewClient().GetAsync("/ordine/" + Codice(f, Consul(2.5m, email: "nuovo@cliente.it")));

        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.DoesNotContain(f.StripeHttp.Richieste, x => x.Path == "/v1/prices");    // non serve un prezzo su Stripe: lo decide il server
        var s = Sessione(f);
        Assert.Equal("49750", s["line_items[0][price_data][unit_amount]"]);              // 2,5 ore x 199 euro
        Assert.Equal("eur", s["line_items[0][price_data][currency]"]);
        Assert.Equal("1", s["line_items[0][quantity]"]);
        Assert.Contains("Consulenza con Alessandro Piacentini: 2,5 ore", s["line_items[0][price_data][product_data][name]"]);
        Assert.Equal("consulenza", s["metadata[tipo]"]);
        Assert.Equal("2.5", s["metadata[ore]"]);
        Assert.Equal("49750", s["metadata[listino]"]);
        Assert.Equal("nuovo@cliente.it", s["customer_email"]);
        Assert.False(s.ContainsKey("metadata[piano]"));
        Assert.Contains("tipo=consulenza", s["success_url"]);
    }

    [Fact]
    public async Task La_consulenza_con_sconto_toglie_i_soldi_con_il_coupon_e_non_dal_prezzo()
    {
        using var f = Nuova();
        await f.NewClient().GetAsync("/ordine/" + Codice(f, Consul(2, 4000)));
        Assert.Equal("4000", f.StripeHttp.Richieste.Single(x => x.Path == "/v1/coupons").Form["amount_off"]);
        var s = Sessione(f);
        Assert.Equal("39800", s["line_items[0][price_data][unit_amount]"]);              // il prezzo pieno: lo sconto è una riga a parte
        Assert.Equal("coupon_test_finto", s["discounts[0][coupon]"]);
    }

    [Fact]
    public async Task Un_link_manomesso_o_scaduto_non_apre_nessun_pagamento()
    {
        using var f = Nuova();
        var c = f.NewClient();
        var buono = Codice(f, Corso(Piano.Avanzato, 10000));
        var manomesso = buono[..^3] + (buono[^3] == 'A' ? "BBB" : "AAA");

        foreach (var token in new[] { manomesso, "non-un-codice", buono.Split('.')[0] })
        {
            var r = await c.GetAsync("/ordine/" + token);
            Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
            Assert.Equal("/acquista?esito=link-non-valido", r.Headers.Location!.ToString());
        }

        f.Time.Advance(TimeSpan.FromDays(8));                                              // il link vale 7 giorni
        Assert.Equal("/acquista?esito=link-non-valido", (await c.GetAsync("/ordine/" + buono)).Headers.Location!.ToString());
        Assert.Empty(f.StripeHttp.Richieste);                                              // nessuna sessione, nessun coupon
    }

    [Fact]
    public async Task Il_link_non_valido_dice_cosa_fare()
    {
        using var f = Nuova();
        var html = WebUtility.HtmlDecode(await (await f.NewClient().GetAsync("/acquista?esito=link-non-valido")).Content.ReadAsStringAsync());
        Assert.Contains("non è valido o è scaduto", html);
        Assert.Contains("Chiedi un nuovo link", html);
    }

    [Fact]
    public async Task Uno_sconto_uguale_al_prezzo_anche_se_firmato_non_crea_un_pagamento_gratis()
    {
        using var f = Nuova();
        var r = await f.NewClient().GetAsync("/ordine/" + Codice(f, Corso(Piano.Base, 99900)));
        Assert.Equal("/acquista?esito=errore", r.Headers.Location!.ToString());
        Assert.DoesNotContain(f.StripeHttp.Richieste, x => x.Path == "/v1/checkout/sessions");
        Assert.DoesNotContain(f.StripeHttp.Richieste, x => x.Path == "/v1/coupons");
    }

    [Fact]
    public async Task Ore_fuori_misura_firmate_comunque_non_creano_un_pagamento()
    {
        using var f = Nuova();
        var r = await f.NewClient().GetAsync("/ordine/" + Codice(f, Consul(50)));
        Assert.Equal("/acquista?esito=errore", r.Headers.Location!.ToString());
        Assert.Empty(f.StripeHttp.Richieste);
    }

    [Fact]
    public async Task Con_i_pagamenti_spenti_il_link_firmato_spiega_e_non_chiama_Stripe()
    {
        using var f = Nuova(stripe: false);
        var r = await f.NewClient().GetAsync("/ordine/" + Codice(f, Consul(1)));
        Assert.Equal("/acquista?esito=non-attivo", r.Headers.Location!.ToString());
        Assert.Empty(f.StripeHttp.Richieste);
    }

    [Fact]
    public async Task Le_aperture_ripetute_dello_stesso_link_vengono_fermate()
    {
        using var f = Nuova();
        var c = f.NewClient();
        var url = "/ordine/" + Codice(f, Consul(1));
        for (var i = 0; i < 12; i++) Assert.Equal(HttpStatusCode.Redirect, (await c.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await c.GetAsync(url)).StatusCode);
    }

    // ================================================================== webhook

    private static string SessioneOrdine(string id, string email, string tipo, long listino, long sconto, string? piano = null, string? ore = null,
        string? nota = null, string pagamento = "paid", string pi = "pi_ord")
    {
        var extra = (piano is null ? "" : $",\"piano\":\"{piano}\"") + (ore is null ? "" : $",\"ore\":\"{ore}\"") + (nota is null ? "" : $",\"nota\":\"{nota}\"");
        var meta = $"{{\"app\":\"corso\",\"tipo\":\"{tipo}\",\"listino\":\"{listino}\",\"sconto\":\"{sconto}\",\"creatoDa\":\"link-firmato\"{extra}}}";
        return $"{{\"id\":\"{id}\",\"object\":\"checkout.session\",\"amount_total\":{listino - sconto},\"currency\":\"eur\","
             + $"\"customer_details\":{{\"email\":\"{email}\",\"name\":\"Mario Rossi\"}},\"metadata\":{meta},\"mode\":\"payment\","
             + $"\"payment_intent\":\"{pi}\",\"payment_status\":\"{pagamento}\",\"status\":\"complete\","
             + $"\"total_details\":{{\"amount_discount\":{sconto},\"amount_shipping\":0,\"amount_tax\":0}}}}";
    }

    private static async Task ConsegnaAsync(CorsoWebApplicationFactory f, string evt, string tipo, string oggetto)
        => Assert.Equal(HttpStatusCode.OK, (await Webhook.InviaAsync(f.NewClient(), Webhook.Evento(evt, tipo, oggetto))).StatusCode);

    private static void ImpostaAdmin(CorsoWebApplicationFactory f, string? email = "admin@test.it")
        => f.Services.GetRequiredService<IOptions<CorsoOptions>>().Value.AdminEmail = email;

    private static List<GECO.Corso.Infrastructure.Mailing.MailMessageData> Per(CorsoWebApplicationFactory f, string inizio)
        => f.Mail.Sent.Where(m => m.Subject.StartsWith(inizio)).ToList();

    [Fact]
    public async Task La_consulenza_pagata_non_crea_account_e_registra_ore_listino_e_sconto()
    {
        using var f = Nuova();
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", SessioneOrdine("cs_c", "nuovo@cliente.it", "consulenza", 59700, 5000, ore: "3", nota: "amico di Luca"));

        Assert.Equal(0, await f.WithDbAsync((db, _) => db.Users.CountAsync(u => u.Email == "nuovo@cliente.it")));      // nessun account
        var p = await f.WithDbAsync((db, _) => db.Pagamenti.AsNoTracking().SingleAsync());
        Assert.Equal(TipoPagamento.Consulenza, p.Tipo);
        Assert.Null(p.Piano);
        Assert.Equal(3m, p.Ore);
        Assert.Equal(54700, p.ImportoCentesimi);
        Assert.Equal(59700, p.ImportoListinoCentesimi);
        Assert.Equal(5000, p.ScontoCentesimi);
        Assert.Equal("amico di Luca", p.NotaSconto);
        Assert.Equal(StatoPagamento.Pagato, p.Stato);
        Assert.NotNull(p.PagatoIl);
        Assert.Null(p.StudenteId);
        Assert.False(p.DaRivedere);

        Assert.Empty(Per(f, "Il tuo accesso"));                                         // niente invito
        var conferma = Assert.Single(Per(f, "Conferma del tuo ordine"));
        Assert.Equal("nuovo@cliente.it", conferma.To);
        Assert.Contains("Consulenza con Alessandro Piacentini: 3 ore", conferma.Text);
        Assert.Contains("Prezzo di listino: 597 €", conferma.Text);
        Assert.Contains("Sconto: -50 €", conferma.Text);
        Assert.Contains("Totale pagato: 547 €", conferma.Text);
        Assert.Contains("fissare insieme l'appuntamento", conferma.Text);
        Assert.Contains("non è una fattura", conferma.Text);
    }

    [Fact]
    public async Task La_consulenza_di_uno_studente_esistente_lo_collega_ma_non_tocca_piano_e_stato()
    {
        using var f = Nuova();
        var s = await f.CreaStudenteAsync("esiste@test.it", Piano.Base);
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", SessioneOrdine("cs_c", "esiste@test.it", "consulenza", 19900, 0, ore: "1"));

        var dopo = await f.WithDbAsync((db, _) => db.Users.AsNoTracking().SingleAsync(u => u.Id == s.Id));
        Assert.Equal(Piano.Base, dopo.Piano);
        Assert.Equal(StatoStudente.Attivo, dopo.Stato);
        Assert.Equal(1, await f.WithDbAsync((db, _) => db.Users.CountAsync()));
        Assert.Equal(s.Id, (await f.WithDbAsync((db, _) => db.Pagamenti.AsNoTracking().SingleAsync())).StudenteId);
        Assert.Empty(Per(f, "Il tuo piano"));
    }

    [Fact]
    public async Task Ogni_ordine_pagato_avvisa_Alessandro_con_cliente_importo_sconto_e_account()
    {
        using var f = Nuova();
        ImpostaAdmin(f);
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", SessioneOrdine("cs_c", "nuovo@cliente.it", "consulenza", 59700, 5000, ore: "3", nota: "amico di Luca"));
        await ConsegnaAsync(f, "evt_2", "checkout.session.completed", SessioneOrdine("cs_k", "corso@cliente.it", "corso", 149900, 10000, piano: "Avanzato", nota: "passaparola", pi: "pi_k"));

        var avvisi = Per(f, "Nuovo ordine");
        Assert.Equal(2, avvisi.Count);
        Assert.All(avvisi, a => Assert.Equal("admin@test.it", a.To));

        var cons = avvisi.Single(a => a.Subject.Contains("Consulenza"));
        Assert.Contains("(547 €)", cons.Subject);
        Assert.Contains("nuovo@cliente.it", cons.Text);
        Assert.Contains("Sconto: 50 € su 597 € (amico di Luca)", cons.Text);
        Assert.Contains("nessun account", cons.Text);
        Assert.Contains("https://corso.test/admin/pagamenti", cons.Text);

        var corso = avvisi.Single(a => a.Subject.Contains("piano Avanzato"));
        Assert.Contains("(1.399 €)", corso.Subject);
        Assert.Contains("nuovo account creato", corso.Text);
        Assert.Contains("(passaparola)", corso.Text);
    }

    [Fact]
    public async Task Senza_un_indirizzo_admin_il_cliente_riceve_la_conferma_e_nessun_avviso_parte()
    {
        using var f = Nuova();
        ImpostaAdmin(f, null);
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", SessioneOrdine("cs_c", "x@cliente.it", "consulenza", 19900, 0, ore: "1"));
        Assert.Single(Per(f, "Conferma del tuo ordine"));
        Assert.Empty(Per(f, "Nuovo ordine"));
    }

    [Fact]
    public async Task Il_corso_con_sconto_registra_listino_e_sconto_e_li_scrive_nella_conferma()
    {
        using var f = Nuova();
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", SessioneOrdine("cs_k", "corso@cliente.it", "corso", 149900, 10000, piano: "Avanzato", nota: "passaparola"));

        var p = await f.WithDbAsync((db, _) => db.Pagamenti.AsNoTracking().SingleAsync());
        Assert.Equal(TipoPagamento.Corso, p.Tipo);
        Assert.Equal(Piano.Avanzato, p.Piano);
        Assert.Equal((139900, 149900, 10000), (p.ImportoCentesimi, p.ImportoListinoCentesimi, p.ScontoCentesimi));
        Assert.Equal("passaparola", p.NotaSconto);

        Assert.Single(Per(f, "Il tuo accesso"));                                       // l'invito parte come prima
        var conferma = Assert.Single(Per(f, "Conferma del tuo ordine"));
        Assert.Contains("Prezzo di listino: 1.499 €", conferma.Text);
        Assert.Contains("Sconto: -100 €", conferma.Text);
        Assert.Contains("Totale pagato: 1.399 €", conferma.Text);
        Assert.DoesNotContain("passaparola", conferma.Text);                           // la nota è interna: il cliente non la vede
        Assert.DoesNotContain("passaparola", conferma.Html);
    }

    [Fact]
    public async Task Senza_sconto_la_conferma_non_parla_di_listino_e_sconto()
    {
        using var f = Nuova();
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", Webhook.Sessione("cs_1", "a@test.it", "Base"));
        var conferma = Assert.Single(Per(f, "Conferma del tuo ordine"));
        Assert.DoesNotContain("Sconto", conferma.Text);
        Assert.DoesNotContain("listino", conferma.Text);
        Assert.Contains("Totale pagato: 999 €", conferma.Text);
        var p = await f.WithDbAsync((db, _) => db.Pagamenti.AsNoTracking().SingleAsync());
        Assert.Equal(99900, p.ImportoListinoCentesimi);                                // senza metadata il listino è il totale
        Assert.Equal(0, p.ScontoCentesimi);
    }

    [Fact]
    public async Task La_consulenza_pagata_a_rate_con_Klarna_si_conferma_solo_a_pagamento_arrivato()
    {
        using var f = Nuova();
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", SessioneOrdine("cs_c", "x@cliente.it", "consulenza", 19900, 0, ore: "1", pagamento: "unpaid"));
        var inAttesa = await f.WithDbAsync((db, _) => db.Pagamenti.AsNoTracking().SingleAsync());
        Assert.Equal(StatoPagamento.InAttesa, inAttesa.Stato);
        Assert.Equal(TipoPagamento.Consulenza, inAttesa.Tipo);
        Assert.Empty(f.Mail.Sent);

        await ConsegnaAsync(f, "evt_2", "checkout.session.async_payment_succeeded", SessioneOrdine("cs_c", "x@cliente.it", "consulenza", 19900, 0, ore: "1"));
        Assert.Equal(StatoPagamento.Pagato, (await f.WithDbAsync((db, _) => db.Pagamenti.AsNoTracking().SingleAsync())).Stato);
        Assert.Single(Per(f, "Conferma del tuo ordine"));
    }

    [Fact]
    public async Task La_consulenza_con_pagamento_differito_fallito_si_segnala()
    {
        using var f = Nuova();
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", SessioneOrdine("cs_c", "x@cliente.it", "consulenza", 19900, 0, ore: "1", pagamento: "unpaid"));
        await ConsegnaAsync(f, "evt_2", "checkout.session.async_payment_failed", SessioneOrdine("cs_c", "x@cliente.it", "consulenza", 19900, 0, ore: "1", pagamento: "unpaid"));
        var p = await f.WithDbAsync((db, _) => db.Pagamenti.AsNoTracking().SingleAsync());
        Assert.Equal(StatoPagamento.Fallito, p.Stato);
        Assert.True(p.DaRivedere);
        Assert.Empty(f.Mail.Sent);
    }

    [Fact]
    public async Task La_stessa_consegna_due_volte_non_manda_due_conferme_ne_due_avvisi()
    {
        using var f = Nuova();
        ImpostaAdmin(f);
        var payload = Webhook.Evento("evt_1", "checkout.session.completed", SessioneOrdine("cs_c", "x@cliente.it", "consulenza", 19900, 0, ore: "1"));
        var c = f.NewClient();
        for (var i = 0; i < 3; i++) Assert.Equal(HttpStatusCode.OK, (await Webhook.InviaAsync(c, payload)).StatusCode);
        // e un evento diverso per la stessa sessione
        await ConsegnaAsync(f, "evt_2", "checkout.session.async_payment_succeeded", SessioneOrdine("cs_c", "x@cliente.it", "consulenza", 19900, 0, ore: "1"));

        Assert.Equal(1, await f.WithDbAsync((db, _) => db.Pagamenti.CountAsync()));
        Assert.Single(Per(f, "Conferma del tuo ordine"));
        Assert.Single(Per(f, "Nuovo ordine"));
    }

    [Fact]
    public async Task Il_rimborso_di_una_consulenza_si_segnala_come_per_il_corso()
    {
        using var f = Nuova();
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", SessioneOrdine("cs_c", "x@cliente.it", "consulenza", 19900, 0, ore: "1", pi: "pi_cons"));
        await ConsegnaAsync(f, "evt_2", "charge.refunded", Webhook.Charge("pi_cons", importo: 19900, rimborsato: 19900));

        var p = await f.WithDbAsync((db, _) => db.Pagamenti.AsNoTracking().SingleAsync());
        Assert.Equal(StatoPagamento.Rimborsato, p.Stato);
        Assert.Equal(19900, p.ImportoRimborsatoCentesimi);
        Assert.True(p.DaRivedere);
    }

    [Fact]
    public async Task Una_consulenza_pagata_senza_email_si_segnala_e_non_manda_conferme()
    {
        using var f = Nuova();
        ImpostaAdmin(f);
        var senzaEmail = SessioneOrdine("cs_c", "", "consulenza", 19900, 0, ore: "1").Replace("\"email\":\"\"", "\"email\":null");
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", senzaEmail);

        var p = await f.WithDbAsync((db, _) => db.Pagamenti.AsNoTracking().SingleAsync());
        Assert.True(p.DaRivedere);
        Assert.Empty(Per(f, "Conferma del tuo ordine"));
        Assert.Single(Per(f, "Ordine pagato da rivedere"));                             // ma Alessandro lo sa subito
    }

    [Fact]
    public async Task Un_SMTP_che_non_risponde_non_perde_il_pagamento()
    {
        using var f = Nuova();
        f.Mail.Fail = true;
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", SessioneOrdine("cs_c", "x@cliente.it", "consulenza", 19900, 0, ore: "1"));
        Assert.Equal(StatoPagamento.Pagato, (await f.WithDbAsync((db, _) => db.Pagamenti.AsNoTracking().SingleAsync())).Stato);
    }

    // ================================================================== pannello admin

    [Fact]
    public async Task La_pagina_pagamenti_e_un_costruttore_corso_ore_sconto_e_scadenza()
    {
        using var f = Nuova();
        await f.CreaStudenteAsync("admin@test.it", Piano.Pro, admin: true);
        using var admin = await HttpHelpers.ClientLoggatoAsync(f, "admin@test.it");
        var html = WebUtility.HtmlDecode(await (await admin.GetAsync("/admin/pagamenti")).Content.ReadAsStringAsync());

        Assert.Contains("Cosa vendi", html);
        Assert.Contains("Nessun corso", html);
        Assert.Contains("Ore di consulenza con te", html);
        Assert.Contains("199 € all'ora", html);
        Assert.Contains("Sconto in euro", html);
        Assert.Contains("Motivo dello sconto", html);
        Assert.Contains("Il link vale", html);
        Assert.Contains("Genera link", html);
        Assert.Contains("solo ore di consulenza", html);                                 // il cliente non riceve il corso
    }

    [Fact]
    public async Task L_elenco_mostra_cosa_e_stato_comprato_con_listino_sconto_e_incassato()
    {
        using var f = Nuova();
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", SessioneOrdine("cs_c", "x@cliente.it", "consulenza", 59700, 5000, ore: "3", nota: "amico"));
        await ConsegnaAsync(f, "evt_2", "checkout.session.completed", Webhook.Sessione("cs_k", "k@cliente.it", "Pro", paymentIntent: "pi_k"));

        var righe = await f.Services.GetRequiredService<AdminService>().ListaPagamentiAsync();
        var cons = righe.Single(r => r.Tipo == TipoPagamento.Consulenza);
        Assert.Equal("Consulenza 3 ore", cons.Cosa);
        Assert.Equal((59700, 5000, 54700), (cons.ListinoCentesimi, cons.ScontoCentesimi, cons.ImportoCentesimi));
        Assert.Equal("amico", cons.NotaSconto);
        Assert.Equal("Piano Pro", righe.Single(r => r.Tipo == TipoPagamento.Corso).Cosa);

        using var _ = f;
        await f.CreaStudenteAsync("admin@test.it", Piano.Pro, admin: true);
        using var admin = await HttpHelpers.ClientLoggatoAsync(f, "admin@test.it");
        var html = WebUtility.HtmlDecode(await (await admin.GetAsync("/admin/pagamenti")).Content.ReadAsStringAsync());
        Assert.Contains("Consulenza 3 ore", html);
        Assert.Contains("597 €", html);
        Assert.Contains("-50 €", html);
        Assert.Contains("547 €", html);
        Assert.Contains("amico", html);
    }

    [Fact]
    public async Task Pagamenti_gia_presenti_prima_di_questa_versione_restano_corsi_senza_sconto()
    {
        using var f = Nuova();
        await f.WithDbAsync(async (db, _) =>
        {
            var p = Pagamento.Create("cs_vecchio", "v@test.it", Piano.Base, StatoPagamento.Pagato, DateTime.UtcNow);
            p.ImportoCentesimi = 99900;
            db.Pagamenti.Add(p);
            await db.SaveChangesAsync();
            return 0;
        });
        var r = (await f.Services.GetRequiredService<AdminService>().ListaPagamentiAsync()).Single();
        Assert.Equal(TipoPagamento.Corso, r.Tipo);
        Assert.Equal("Piano Base", r.Cosa);
        Assert.Equal(0, r.ScontoCentesimi);
    }

    // ================================================================== fatturazione, condizioni, CSV

    [Fact]
    public async Task Il_pagamento_chiede_indirizzo_partita_IVA_facoltativa_e_mostra_le_condizioni()
    {
        using var f = Nuova();
        await f.NewClient().GetAsync("/ordine/" + Codice(f, Consul(1)));
        await f.NewClient().GetAsync("/acquista/base");
        foreach (var s in f.StripeHttp.Richieste.Where(r => r.Path == "/v1/checkout/sessions").Select(r => r.Form))
        {
            Assert.Equal("required", s["billing_address_collection"]);
            Assert.Equal("true", s["tax_id_collection[enabled]"], ignoreCase: true);
            Assert.Equal("always", s["customer_creation"]);
            Assert.Contains("https://corso.test/termini", s["custom_text[submit][message]"]);
        }
        var corso = f.StripeHttp.Richieste.Where(r => r.Path == "/v1/checkout/sessions").Select(r => r.Form).Single(s => s.GetValueOrDefault("metadata[tipo]") != "consulenza");
        Assert.Contains("perdi il diritto di recesso", corso["custom_text[submit][message]"]);
        var cons = f.StripeHttp.Richieste.Where(r => r.Path == "/v1/checkout/sessions").Select(r => r.Form).Single(s => s.GetValueOrDefault("metadata[tipo]") == "consulenza");
        Assert.Contains("14 giorni per recedere", cons["custom_text[submit][message]"]);
        Assert.DoesNotContain("perdi il diritto", cons["custom_text[submit][message]"]);
    }

    [Fact]
    public async Task La_pagina_dei_termini_e_pubblica_e_parla_di_recesso_per_corso_e_consulenze()
    {
        using var f = Nuova();
        var html = WebUtility.HtmlDecode(await (await f.NewClient().GetAsync("/termini")).Content.ReadAsStringAsync());
        Assert.Contains("14 giorni", html);
        Assert.Contains("Corso registrato", html);
        Assert.Contains("Consulenze", html);
        Assert.Contains("non è una fattura", html);
        Assert.Contains("Rimborso entro 6 mesi", html);
        Assert.Contains("non hai trovato clienti", html);
    }

    [Fact]
    public async Task I_dati_di_fatturazione_del_cliente_si_salvano_e_Alessandro_sa_che_serve_una_fattura()
    {
        using var f = Nuova();
        ImpostaAdmin(f);
        var json = SessioneOrdine("cs_c", "x@azienda.it", "consulenza", 19900, 0, ore: "1")
            .Replace("\"name\":\"Mario Rossi\"", "\"name\":\"Rossi Srl\",\"address\":{\"country\":\"IT\"},\"tax_ids\":[{\"type\":\"eu_vat\",\"value\":\"IT01234567890\"}]");
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", json);

        var p = await f.WithDbAsync((db, _) => db.Pagamenti.AsNoTracking().SingleAsync());
        Assert.Equal("Rossi Srl", p.Intestatario);
        Assert.Equal("eu_vat IT01234567890", p.PartitaIva);
        Assert.Equal("IT", p.Paese);
        var avviso = Assert.Single(Per(f, "Nuovo ordine"));
        Assert.Contains("servirà una fattura", avviso.Text);
        Assert.Contains("IT01234567890", avviso.Text);
    }

    [Fact]
    public async Task Senza_dati_di_fatturazione_il_pagamento_funziona_lo_stesso()
    {
        using var f = Nuova();
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", SessioneOrdine("cs_c", "x@cliente.it", "consulenza", 19900, 0, ore: "1"));
        var p = await f.WithDbAsync((db, _) => db.Pagamenti.AsNoTracking().SingleAsync());
        Assert.Null(p.PartitaIva);
        Assert.Null(p.Paese);
        Assert.Equal(StatoPagamento.Pagato, p.Stato);
    }

    [Fact]
    public async Task Il_CSV_dei_pagamenti_e_solo_per_l_admin_e_non_esegue_formule()
    {
        using var f = Nuova();
        var json = SessioneOrdine("cs_c", "x@azienda.it", "consulenza", 59700, 5000, ore: "3", nota: "=cmd|calc")
            .Replace("\"name\":\"Mario Rossi\"", "\"name\":\"=HYPERLINK(1)\"");
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", json);

        Assert.NotEqual(HttpStatusCode.OK, (await f.NewClient().GetAsync("/admin/api/pagamenti.csv")).StatusCode);

        await f.CreaStudenteAsync("admin@test.it", Piano.Pro, admin: true);
        using var admin = await HttpHelpers.ClientLoggatoAsync(f, "admin@test.it");
        var r = await admin.GetAsync("/admin/api/pagamenti.csv");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("text/csv", r.Content.Headers.ContentType!.MediaType);
        var csv = await r.Content.ReadAsStringAsync();
        Assert.Contains("Numero ordine;Data pagamento", csv);
        Assert.Contains("Consulenza 3 ore;597,00;50,00;547,00;0,00;EUR", csv);
        Assert.DoesNotContain(";=HYPERLINK", csv);
        Assert.DoesNotContain(";=cmd", csv);
        Assert.Contains("'=HYPERLINK(1)", csv);
    }

    // ================================================================== ordine misto: corso + ore nello stesso link

    private static OrdineLink Misto(Piano p, decimal ore, long sconto = 0, string? email = null, string? nota = null) => new(TipoOrdine.Misto, p, ore, sconto, email, nota);

    [Fact]
    public void Corso_e_consulenza_insieme_si_sommano_e_lo_sconto_vale_sul_totale()
    {
        var r = OrdineCalcolo.Calcola(Misto(Piano.Avanzato, 2, 5000), ListinoEur(), Cons);
        Assert.True(r.Ok, r.Errore);
        Assert.Equal(149900, r.Corso);
        Assert.Equal(39800, r.Consulenza);
        Assert.Equal((189700, 5000, 184700), (r.Listino, r.Sconto, r.Totale));
        Assert.Equal("Italian AI Specialist: piano Avanzato + Consulenza con Alessandro Piacentini: 2 ore", r.Descrizione);
    }

    [Fact]
    public void L_ordine_misto_ha_bisogno_di_tutte_e_due_le_cose()
    {
        Assert.False(OrdineCalcolo.Calcola(new OrdineLink(TipoOrdine.Misto, null, 2, 0, null, null), ListinoEur(), Cons).Ok);
        Assert.False(OrdineCalcolo.Calcola(new OrdineLink(TipoOrdine.Misto, Piano.Base, null, 0, null, null), ListinoEur(), Cons).Ok);
        Assert.False(OrdineCalcolo.Calcola(Misto(Piano.Base, 1.3m), ListinoEur(), Cons).Ok);              // non a mezz'ora
        Assert.False(OrdineCalcolo.Calcola(Misto(Piano.Base, 1, 99900 + 19900), ListinoEur(), Cons).Ok);  // sconto pari al totale
    }

    [Fact]
    public void Il_link_misto_si_firma_e_non_si_puo_trasformare_in_solo_corso()
    {
        var s = Servizio();
        var token = s.Crea(Misto(Piano.Pro, 1.5m, 1000, "a@b.it", "nota"), TimeSpan.FromDays(7));
        Assert.Equal(Misto(Piano.Pro, 1.5m, 1000, "a@b.it", "nota"), s.Verifica(token));
        var solo = s.Crea(Corso(Piano.Pro, 1000, "a@b.it", "nota"), TimeSpan.FromDays(7)).Split('.');
        Assert.Null(s.Verifica(token.Split('.')[0] + "." + solo[1]));
    }

    [Fact]
    public async Task Il_link_misto_porta_a_Stripe_con_due_righe_corso_e_consulenza_e_lo_sconto()
    {
        using var f = Nuova();
        var r = await f.NewClient().GetAsync("/ordine/" + Codice(f, Misto(Piano.Avanzato, 2, 5000, "cliente@azienda.it")));
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.StartsWith("https://checkout.stripe.com/", r.Headers.Location!.ToString());

        var s = Sessione(f);
        Assert.Equal("price_lk_corso_avanzato", s["line_items[0][price]"]);
        Assert.Equal("39800", s["line_items[1][price_data][unit_amount]"]);
        Assert.Contains("Consulenza con Alessandro Piacentini: 2 ore", s["line_items[1][price_data][product_data][name]"]);
        Assert.Equal("5000", f.StripeHttp.Richieste.Single(x => x.Path == "/v1/coupons").Form["amount_off"]);
        Assert.Equal("misto", s["metadata[tipo]"]);
        Assert.Equal("Avanzato", s["metadata[piano]"]);
        Assert.Equal("2", s["metadata[ore]"]);
        Assert.Equal("189700", s["metadata[listino]"]);
        Assert.Contains("tipo=misto", s["success_url"]);
        Assert.Contains("perdi il diritto di recesso", s["custom_text[submit][message]"]);   // le condizioni del corso...
        Assert.Contains("per la consulenza", s["custom_text[submit][message]"]);             // ...e quelle della consulenza
    }

    [Fact]
    public async Task Pagando_corso_e_consulenza_nasce_l_account_e_si_registrano_le_ore()
    {
        using var f = Nuova();
        ImpostaAdmin(f);
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", SessioneOrdine("cs_m", "nuovo@cliente.it", "misto", 189700, 5000, piano: "Avanzato", ore: "2", nota: "amico"));

        var u = await f.WithDbAsync((db, _) => db.Users.AsNoTracking().SingleAsync(x => x.Email == "nuovo@cliente.it"));
        Assert.Equal(Piano.Avanzato, u.Piano);

        var p = await f.WithDbAsync((db, _) => db.Pagamenti.AsNoTracking().SingleAsync());
        Assert.Equal(TipoPagamento.Misto, p.Tipo);
        Assert.Equal(Piano.Avanzato, p.Piano);
        Assert.Equal(2m, p.Ore);
        Assert.Equal((184700, 189700, 5000), (p.ImportoCentesimi, p.ImportoListinoCentesimi, p.ScontoCentesimi));
        Assert.Equal(u.Id, p.StudenteId);

        Assert.Single(Per(f, "Il tuo accesso"));                                          // l'invito per il corso
        var conferma = Assert.Single(Per(f, "Conferma del tuo ordine"));
        Assert.Contains("piano Avanzato + Consulenza con Alessandro Piacentini: 2 ore", conferma.Text);
        Assert.Contains("Totale pagato: 1.847 €", conferma.Text);
        Assert.Contains("fissare insieme l'appuntamento", conferma.Text);
        var avviso = Assert.Single(Per(f, "Nuovo ordine"));
        Assert.Contains("Consulenza con Alessandro Piacentini: 2 ore", avviso.Text);
    }

    [Fact]
    public async Task Pagando_corso_e_consulenza_chi_ha_gia_un_account_passa_di_piano_e_le_ore_restano_registrate()
    {
        using var f = Nuova();
        var s = await f.CreaStudenteAsync("esiste@test.it", Piano.Base);
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", SessioneOrdine("cs_m", "esiste@test.it", "misto", 169800, 0, piano: "Avanzato", ore: "1"));
        Assert.Equal(Piano.Avanzato, (await f.WithDbAsync((db, _) => db.Users.AsNoTracking().SingleAsync(u => u.Id == s.Id))).Piano);
        var p = await f.WithDbAsync((db, _) => db.Pagamenti.AsNoTracking().SingleAsync());
        Assert.Equal((TipoPagamento.Misto, 1m), (p.Tipo, p.Ore));
        Assert.Single(Per(f, "Conferma del tuo ordine"));
    }

    [Fact]
    public async Task Nell_elenco_l_ordine_misto_si_legge_corso_piu_consulenza()
    {
        using var f = Nuova();
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", SessioneOrdine("cs_m", "x@cliente.it", "misto", 189700, 0, piano: "Avanzato", ore: "2"));
        var riga = (await f.Services.GetRequiredService<AdminService>().ListaPagamentiAsync()).Single();
        Assert.Equal("Piano Avanzato + consulenza 2 ore", riga.Cosa);
    }
}
