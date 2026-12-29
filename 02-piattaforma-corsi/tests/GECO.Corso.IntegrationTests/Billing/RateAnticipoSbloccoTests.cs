using System.Net;
using GECO.Corso.Domain.Entities;
using GECO.Corso.Domain.Enums;
using GECO.Corso.IntegrationTests.Infrastructure;
using GECO.Corso.Infrastructure;
using GECO.Corso.Infrastructure.Video;
using GECO.Corso.Web.Billing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace GECO.Corso.IntegrationTests.Billing;

/// <summary>Anticipo e sblocco progressivo sulle rate: prezzi, link, checkout, e accesso reale alle lezioni man mano che si paga.</summary>
public class RateAnticipoSbloccoTests
{
    private const string Chiave = "una-chiave-di-prova-lunga-almeno-trentadue-caratteri-0123";
    private static readonly string[] Lezioni = ["0.1", "1.1", "1.2", "1.3", "1.4", "1.5", "1.6", "1.7", "1.8", "2.1"];   // 10 lezioni Base, in ordine
    private static CorsoWebApplicationFactory Nuova() { var f = new CorsoWebApplicationFactory { StripeAbilitato = true }; _ = f.NewClient(); return f; }
    private static readonly ConsulenzaOptions Cons = new();
    private static Listino ListinoEur() => new(new Dictionary<Piano, PrezzoPiano> { [Piano.Base] = new(99900, "eur"), [Piano.Avanzato] = new(149900, "eur"), [Piano.Pro] = new(199900, "eur") });
    private static OrdineLink Rate(Piano p, int rate, long rata, long? anticipo = null, bool prog = false, string? email = null)
        => new(TipoOrdine.Rate, p, null, 0, email, null, rate, rata, anticipo, prog);

    // ================================================================== prezzi e link

    [Fact]
    public void L_anticipo_si_somma_alle_rate_nel_totale()
    {
        var r = OrdineCalcolo.Calcola(Rate(Piano.Avanzato, 10, 13000, 30000), ListinoEur(), Cons);
        Assert.True(r.Ok, r.Errore);
        Assert.Equal((30000L, 13000L, 10, 160000L), (r.Anticipo, r.Rata, r.Rate, r.Totale));
        Assert.Contains("con anticipo di 300 €", r.Descrizione);
    }

    [Theory]
    [InlineData(10L)]       // sotto il minimo di Stripe
    [InlineData(-5L)]
    public void Un_anticipo_non_valido_e_rifiutato(long anticipo)
        => Assert.False(OrdineCalcolo.Calcola(Rate(Piano.Base, 12, 10000, anticipo), ListinoEur(), Cons).Ok);

    [Fact]
    public void Senza_anticipo_il_totale_resta_rata_per_rate()
        => Assert.Equal(120000, OrdineCalcolo.Calcola(Rate(Piano.Base, 12, 10000), ListinoEur(), Cons).Totale);

    private static LinkFirmatoService Servizio()
        => new(Options.Create(new VideoTokenOptions { Key = Chiave }), new FakeTimeProvider(new DateTimeOffset(2026, 11, 26, 10, 0, 0, TimeSpan.Zero)));

    [Fact]
    public void Anticipo_e_sblocco_progressivo_stanno_nel_link_firmato_e_non_si_cambiano()
    {
        var s = Servizio();
        var ordine = Rate(Piano.Avanzato, 12, 13000, 30000, true, "a@b.it");
        var token = s.Crea(ordine, TimeSpan.FromDays(7));
        Assert.Equal(ordine, s.Verifica(token));

        // lo stesso link senza anticipo né sblocco: la firma non torna
        var senza = s.Crea(Rate(Piano.Avanzato, 12, 13000, null, false, "a@b.it"), TimeSpan.FromDays(7)).Split('.');
        Assert.Null(s.Verifica(token.Split('.')[0] + "." + senza[1]));
        Assert.Null(s.Verifica(senza[0] + "." + token.Split('.')[1]));
    }

    private static string Codice(CorsoWebApplicationFactory f, OrdineLink o) => f.Services.GetRequiredService<LinkFirmatoService>().Crea(o, TimeSpan.FromDays(7));

    [Fact]
    public async Task Il_checkout_aggiunge_la_riga_dell_anticipo_e_porta_i_dati_nei_metadata()
    {
        using var f = Nuova();
        var r = await f.NewClient().GetAsync("/ordine/" + Codice(f, Rate(Piano.Avanzato, 12, 13000, 30000, true)));
        Assert.StartsWith("https://checkout.stripe.com/", r.Headers.Location!.ToString());
        var s = f.StripeHttp.Richieste.Single(x => x.Path == "/v1/checkout/sessions").Form;

        Assert.Equal("subscription", s["mode"]);
        Assert.Equal("13000", s["line_items[0][price_data][unit_amount]"]);
        Assert.Equal("month", s["line_items[0][price_data][recurring][interval]"]);
        Assert.Equal("30000", s["line_items[1][price_data][unit_amount]"]);             // anticipo: una tantum, nello stesso Checkout
        Assert.False(s.ContainsKey("line_items[1][price_data][recurring][interval]"));
        Assert.Contains("Anticipo", s["line_items[1][price_data][product_data][name]"]);
        Assert.Equal("30000", s["metadata[anticipo]"]);
        Assert.Equal("1", s["metadata[progressivo]"]);
        Assert.Equal("1", s["subscription_data[metadata][progressivo]"]);
        Assert.Contains("man mano che le rate vengono pagate", s["custom_text[submit][message]"]);
    }

    [Fact]
    public async Task Senza_anticipo_ne_sblocco_il_checkout_resta_quello_di_prima()
    {
        using var f = Nuova();
        await f.NewClient().GetAsync("/ordine/" + Codice(f, Rate(Piano.Avanzato, 12, 13000)));
        var s = f.StripeHttp.Richieste.Single(x => x.Path == "/v1/checkout/sessions").Form;
        Assert.False(s.ContainsKey("line_items[1][price_data][unit_amount]"));
        Assert.False(s.ContainsKey("metadata[anticipo]"));
        Assert.False(s.ContainsKey("metadata[progressivo]"));
        Assert.DoesNotContain("man mano", s["custom_text[submit][message]"]);
    }

    // ================================================================== accesso reale

    private static string Sessione(string id, string email, int rate, long rata, long anticipo, bool prog, string sub = "sub_1")
    {
        var meta = "\"app\":\"corso\",\"tipo\":\"rate\",\"piano\":\"Base\",\"rate\":\"" + rate + "\",\"rata\":\"" + rata + "\",\"creatoDa\":\"link-firmato\""
                 + (anticipo > 0 ? ",\"anticipo\":\"" + anticipo + "\"" : "") + (prog ? ",\"progressivo\":\"1\"" : "");
        return "{\"id\":\"" + id + "\",\"object\":\"checkout.session\",\"mode\":\"subscription\",\"amount_total\":" + (anticipo + rata) + ",\"currency\":\"eur\","
             + "\"customer\":\"cus_1\",\"subscription\":\"" + sub + "\",\"customer_details\":{\"email\":\"" + email + "\",\"name\":\"Mario Rossi\"},"
             + "\"metadata\":{" + meta + "},\"payment_status\":\"paid\",\"status\":\"complete\"}";
    }

    private static string Fattura(string id, string sub = "sub_1")
        => "{\"id\":\"" + id + "\",\"object\":\"invoice\",\"amount_paid\":10000,\"currency\":\"eur\",\"billing_reason\":\"subscription_cycle\",\"subscription\":\"" + sub + "\"}";

    private static async Task ConsegnaAsync(CorsoWebApplicationFactory f, string evt, string tipo, string oggetto)
        => Assert.Equal(HttpStatusCode.OK, (await Webhook.InviaAsync(f.NewClient(), Webhook.Evento(evt, tipo, oggetto))).StatusCode);

    private static async Task<Dictionary<string, Guid>> PreparaAsync(CorsoWebApplicationFactory f)
    {
        var allegati = new Dictionary<string, Guid>();
        foreach (var n in Lezioni)
        {
            await f.PreparaLezioneAsync(n, true);
            allegati[n] = await f.WithDbAsync((db, _) => db.Allegati.Where(a => a.Lezione.Numero == n).Select(a => a.Id).SingleAsync());
        }
        return allegati;
    }

    private static async Task<string> AperteAsync(CorsoWebApplicationFactory f, HttpClient c, Dictionary<string, Guid> allegati)
    {
        var aperte = new List<string>();
        foreach (var n in Lezioni) if ((await c.GetAsync("/allegati/" + allegati[n])).StatusCode == HttpStatusCode.OK) aperte.Add(n);
        return string.Join(",", aperte);
    }

    [Fact]
    public async Task Le_lezioni_si_aprono_man_mano_che_le_rate_vengono_pagate()
    {
        using var f = Nuova();
        var allegati = await PreparaAsync(f);
        await f.CreaStudenteAsync("a@cliente.it", Piano.Base);
        using var c = await HttpHelpers.ClientLoggatoAsync(f, "a@cliente.it");

        // 4 rate da 100, nessun anticipo: la prima apre il 25% (9 lezioni a rate -> 3; la 0.1 introduttiva è sempre aperta e non conta)
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", Sessione("cs_r", "a@cliente.it", 4, 10000, 0, true));
        Assert.Equal("0.1,1.1,1.2,1.3", await AperteAsync(f, c, allegati));

        // la lezione fuori limite si vede col lucchetto e il messaggio giusto, non con quello del piano superiore
        var chiusa = WebUtility.HtmlDecode(await (await c.GetAsync("/lezione/1.4")).Content.ReadAsStringAsync());
        Assert.Contains("data-rate-lock", chiusa);
        Assert.Contains("si sblocca con le prossime rate", chiusa);
        Assert.DoesNotContain("data-lock", chiusa.Replace("data-rate-lock", ""));
        var aperta = WebUtility.HtmlDecode(await (await c.GetAsync("/lezione/1.1")).Content.ReadAsStringAsync());
        Assert.DoesNotContain("data-rate-lock", aperta);
        Assert.Contains("con le prossime rate", WebUtility.HtmlDecode(await (await c.GetAsync("/modulo/1")).Content.ReadAsStringAsync()));
        Assert.Contains("Si sblocca con le prossime rate", WebUtility.HtmlDecode(await (await c.GetAsync("/modulo/1")).Content.ReadAsStringAsync()));

        // seconda rata: metà (5 su 9)
        await ConsegnaAsync(f, "evt_2", "invoice.paid", Fattura("in_2"));
        Assert.Equal("0.1,1.1,1.2,1.3,1.4,1.5", await AperteAsync(f, c, allegati));

        // terza: 75% (8)
        await ConsegnaAsync(f, "evt_3", "invoice.paid", Fattura("in_3"));
        Assert.Equal(8, (await AperteAsync(f, c, allegati)).Split(',').Length);

        // ultima: tutto, e l'abbonamento è completato
        await ConsegnaAsync(f, "evt_4", "invoice.paid", Fattura("in_4"));
        Assert.Equal(string.Join(",", Lezioni), await AperteAsync(f, c, allegati));
        Assert.Equal(StatoAbbonamento.Completato, (await f.WithDbAsync((db, _) => db.Abbonamenti.AsNoTracking().SingleAsync())).Stato);
    }

    [Fact]
    public async Task L_anticipo_apre_subito_una_parte_maggiore()
    {
        using var f = Nuova();
        var allegati = await PreparaAsync(f);
        await f.CreaStudenteAsync("a@cliente.it", Piano.Base);
        using var c = await HttpHelpers.ClientLoggatoAsync(f, "a@cliente.it");

        // anticipo 200 + 4 rate da 100 = 600: pagati subito 300 (anticipo + prima rata) = metà -> 5 lezioni
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", Sessione("cs_r", "a@cliente.it", 4, 10000, 20000, true));
        Assert.Equal("0.1,1.1,1.2,1.3,1.4,1.5", await AperteAsync(f, c, allegati));

        var ab = await f.WithDbAsync((db, _) => db.Abbonamenti.AsNoTracking().SingleAsync());
        Assert.Equal((20000L, 10000L, true), (ab.AnticipoCentesimi, ab.RataCentesimi, ab.SbloccoProgressivo));
        var p = await f.WithDbAsync((db, _) => db.Pagamenti.AsNoTracking().SingleAsync());
        Assert.Equal(30000, p.ImportoCentesimi);                                          // quello che ha davvero pagato oggi
        var conferma = Assert.Single(f.Mail.Sent.Where(m => m.Subject.StartsWith("Conferma del tuo ordine")));
        Assert.Contains("anticipo di 200 €", conferma.Text);
        Assert.Contains("man mano che paghi le rate", conferma.Text);
    }

    [Fact]
    public async Task Senza_sblocco_progressivo_l_accesso_e_completo_da_subito()
    {
        using var f = Nuova();
        var allegati = await PreparaAsync(f);
        await f.CreaStudenteAsync("a@cliente.it", Piano.Base);
        using var c = await HttpHelpers.ClientLoggatoAsync(f, "a@cliente.it");
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", Sessione("cs_r", "a@cliente.it", 12, 10000, 0, false));
        Assert.Equal(string.Join(",", Lezioni), await AperteAsync(f, c, allegati));
    }

    [Fact]
    public async Task Chi_non_paga_a_rate_non_ha_nessun_limite()
    {
        using var f = Nuova();
        var allegati = await PreparaAsync(f);
        await f.CreaStudenteAsync("normale@cliente.it", Piano.Base);
        using var c = await HttpHelpers.ClientLoggatoAsync(f, "normale@cliente.it");
        Assert.Equal(string.Join(",", Lezioni), await AperteAsync(f, c, allegati));
    }

    [Fact]
    public async Task L_admin_vede_tutto_anche_se_e_in_prova_con_le_rate()
    {
        using var f = Nuova();
        var allegati = await PreparaAsync(f);
        await f.CreaStudenteAsync("admin@test.it", Piano.Pro, admin: true);
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", Sessione("cs_r", "admin@test.it", 4, 10000, 0, true));
        using var c = await HttpHelpers.ClientLoggatoAsync(f, "admin@test.it");
        Assert.Equal(string.Join(",", Lezioni), await AperteAsync(f, c, allegati));
    }

    [Fact]
    public async Task Se_le_rate_si_interrompono_resta_la_sospensione_e_non_solo_il_limite()
    {
        using var f = Nuova();
        await PreparaAsync(f);
        await f.CreaStudenteAsync("a@cliente.it", Piano.Base);
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", Sessione("cs_r", "a@cliente.it", 4, 10000, 0, true));
        await ConsegnaAsync(f, "evt_2", "customer.subscription.deleted", "{\"id\":\"sub_1\",\"object\":\"subscription\",\"status\":\"canceled\"}");
        var u = await f.WithDbAsync((db, _) => db.Users.AsNoTracking().SingleAsync(x => x.Email == "a@cliente.it"));
        Assert.Equal(StatoStudente.Sospeso, u.Stato);
    }
}
