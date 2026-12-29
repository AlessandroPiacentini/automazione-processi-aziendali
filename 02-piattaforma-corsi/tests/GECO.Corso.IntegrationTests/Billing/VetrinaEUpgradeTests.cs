using System.Net;
using GECO.Corso.Domain.Enums;
using GECO.Corso.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GECO.Corso.IntegrationTests.Billing;

/// <summary>Il link pubblico di vendita e il passaggio di piano (si paga solo la differenza).</summary>
public class VetrinaEUpgradeTests
{
    private static CorsoWebApplicationFactory Nuova(bool stripe = true)
    {
        var f = new CorsoWebApplicationFactory { StripeAbilitato = stripe };
        _ = f.NewClient();
        return f;
    }

    /// <summary>Pubblica tutte le lezioni tranne le bozze del modulo V e la 4.3 (rimandata).</summary>
    private static Task PubblicaCatalogoAsync(CorsoWebApplicationFactory f)
        => f.WithDbAsync(async (db, _) =>
        {
            foreach (var l in db.Lezioni.Include(x => x.Modulo)) l.Pubblicata = l.Modulo!.Codice != "V" && l.Numero != "4.3";
            await db.SaveChangesAsync();
            return 0;
        });

    private static async Task<string> TestoAsync(HttpClient c, string url)
        => WebUtility.HtmlDecode(await (await c.GetAsync(url)).Content.ReadAsStringAsync());

    private static Dictionary<string, string> Sessione(CorsoWebApplicationFactory f)
        => f.StripeHttp.Richieste.Single(r => r.Path == "/v1/checkout/sessions").Form;

    // ------------------------------------------------------------------ link pubblico

    [Theory]
    [InlineData("base", "Base", "price_lk_corso_base")]
    [InlineData("avanzato", "Avanzato", "price_lk_corso_avanzato")]
    [InlineData("PRO", "Pro", "price_lk_corso_pro")]
    public async Task Il_link_pubblico_porta_a_Stripe_senza_email_con_il_prezzo_giusto(string slug, string piano, string prezzo)
    {
        using var f = Nuova();
        var r = await f.NewClient().GetAsync($"/acquista/{slug}");

        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.Equal("https://checkout.stripe.com/c/pay/cs_test_finta", r.Headers.Location!.ToString());
        var s = Sessione(f);
        Assert.False(s.ContainsKey("customer_email"));                   // l'email la chiede Stripe
        Assert.Equal(prezzo, s["line_items[0][price]"]);
        Assert.Equal("payment", s["mode"]);
        Assert.Equal("corso", s["metadata[app]"]);
        Assert.Equal(piano, s["metadata[piano]"]);
        Assert.Equal("vetrina", s["metadata[creatoDa]"]);
    }

    [Fact]
    public async Task Un_piano_inesistente_rimanda_alla_vetrina_senza_toccare_Stripe()
    {
        using var f = Nuova();
        var r = await f.NewClient().GetAsync("/acquista/platino");
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.Equal("/acquista", r.Headers.Location!.ToString());
        Assert.Empty(f.StripeHttp.Richieste);
    }

    [Fact]
    public async Task Con_i_pagamenti_spenti_il_link_spiega_e_non_chiama_Stripe()
    {
        using var f = Nuova(stripe: false);
        var r = await f.NewClient().GetAsync("/acquista/base");
        Assert.Equal("/acquista?esito=non-attivo", r.Headers.Location!.ToString());
        Assert.Empty(f.StripeHttp.Richieste);
    }

    [Fact]
    public async Task Se_Stripe_non_ha_il_prezzo_il_cliente_torna_alla_vetrina_con_un_errore()
    {
        using var f = Nuova();
        f.StripeHttp.PrezziNoti.Remove("corso_pro");
        var r = await f.NewClient().GetAsync("/acquista/pro");
        Assert.Equal("/acquista?esito=errore", r.Headers.Location!.ToString());
        Assert.DoesNotContain(f.StripeHttp.Richieste, x => x.Path == "/v1/checkout/sessions");
    }

    [Fact]
    public async Task Troppe_richieste_dallo_stesso_indirizzo_vengono_fermate()
    {
        using var f = Nuova();
        var c = f.NewClient();
        for (var i = 0; i < 12; i++) Assert.Equal(HttpStatusCode.Redirect, (await c.GetAsync("/acquista/base")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await c.GetAsync("/acquista/base")).StatusCode);
        Assert.Equal(12, f.StripeHttp.Richieste.Count(x => x.Path == "/v1/checkout/sessions"));
    }

    // ------------------------------------------------------------------ vetrina

    [Fact]
    public async Task La_vetrina_e_pubblica_mostra_i_prezzi_di_Stripe_e_i_conteggi_veri()
    {
        using var f = Nuova();
        await PubblicaCatalogoAsync(f);
        var c = f.NewClient();
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/acquista")).StatusCode);
        var html = await TestoAsync(c, "/acquista");

        Assert.Contains("999 €", html);
        Assert.Contains("1.499 €", html);
        Assert.Contains("1.999 €", html);
        Assert.Contains("/acquista/base", html);
        Assert.Contains("/acquista/avanzato", html);
        Assert.Contains("/acquista/pro", html);
        Assert.Contains("Se parti dal Base, passi a questo con 500 € in più.", html);
        // la tabella conta le lezioni dal catalogo, non da un numero scritto a mano
        Assert.Contains("Lezioni in tutto", html);
        Assert.Contains("Sessioni 1-to-1", html);
    }

    [Fact]
    public async Task Senza_prezzi_la_vetrina_non_inventa_cifre_e_propone_di_scrivere()
    {
        using var f = Nuova(stripe: false);
        var html = await (await f.NewClient().GetAsync("/acquista")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("999 €", html);
        Assert.DoesNotContain("/acquista/base", html);
        Assert.Contains("Scrivici per il piano", html);
        Assert.Contains("Su richiesta", html);
    }

    // ------------------------------------------------------------------ passaggio di piano

    [Fact]
    public async Task Il_passaggio_da_Base_ad_Avanzato_fa_pagare_solo_la_differenza()
    {
        using var f = Nuova();
        var s = await f.CreaStudenteAsync("base@test.it", Piano.Base);
        using var c = await HttpHelpers.ClientLoggatoAsync(f, "base@test.it");

        var r = await c.GetAsync("/passa-a/avanzato");

        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.StartsWith("https://checkout.stripe.com/", r.Headers.Location!.ToString());
        var form = Sessione(f);
        Assert.Equal("base@test.it", form["customer_email"]);                       // l'email dell'account, non modificabile
        Assert.Equal("50000", form["line_items[0][price_data][unit_amount]"]);      // 1.499 - 999 = 500 euro
        Assert.Equal("eur", form["line_items[0][price_data][currency]"]);
        Assert.False(form.ContainsKey("line_items[0][price]"));                      // non il prezzo pieno
        Assert.Equal("Avanzato", form["metadata[piano]"]);
        Assert.Equal("Base", form["metadata[upgradeDa]"]);
        Assert.Equal("upgrade", form["metadata[creatoDa]"]);
        Assert.Equal(s.Id.ToString(), form["metadata[studenteId]"]);
    }

    [Fact]
    public async Task Da_Avanzato_a_Pro_la_differenza_e_di_500_euro()
    {
        using var f = Nuova();
        await f.CreaStudenteAsync("av@test.it", Piano.Avanzato);
        using var c = await HttpHelpers.ClientLoggatoAsync(f, "av@test.it");
        await c.GetAsync("/passa-a/pro");
        Assert.Equal("50000", Sessione(f)["line_items[0][price_data][unit_amount]"]);
    }

    [Theory]
    [InlineData(Piano.Base, "base")]
    [InlineData(Piano.Avanzato, "base")]
    [InlineData(Piano.Avanzato, "avanzato")]
    [InlineData(Piano.Pro, "avanzato")]
    [InlineData(Piano.Pro, "pro")]
    public async Task Non_si_puo_passare_allo_stesso_piano_o_a_uno_inferiore(Piano attuale, string slug)
    {
        using var f = Nuova();
        await f.CreaStudenteAsync("x@test.it", attuale);
        using var c = await HttpHelpers.ClientLoggatoAsync(f, "x@test.it");
        var r = await c.GetAsync($"/passa-a/{slug}");
        Assert.Equal("/piano", r.Headers.Location!.ToString());
        Assert.DoesNotContain(f.StripeHttp.Richieste, x => x.Path == "/v1/checkout/sessions");
    }

    [Fact]
    public async Task Il_passaggio_richiede_l_accesso()
    {
        using var f = Nuova();
        var r = await f.NewClient().GetAsync("/passa-a/avanzato");
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.Contains("/accedi", r.Headers.Location!.ToString());
        Assert.Empty(f.StripeHttp.Richieste);
    }

    [Fact]
    public async Task Uno_studente_sospeso_non_puo_aprire_un_pagamento()
    {
        using var f = Nuova();
        await f.CreaStudenteAsync("sosp@test.it", Piano.Base, StatoStudente.Sospeso);
        // il sospeso non entra nemmeno: il login fallisce e l'endpoint resta chiuso
        var c = f.NewClient();
        await HttpHelpers.LoginAsync(c, "sosp@test.it", CorsoWebApplicationFactory.Password);
        var r = await c.GetAsync("/passa-a/avanzato");
        Assert.Contains("/accedi", r.Headers.Location!.ToString());
        Assert.Empty(f.StripeHttp.Richieste);
    }

    [Fact]
    public async Task Con_i_pagamenti_spenti_il_passaggio_spiega_di_scrivere()
    {
        using var f = Nuova(stripe: false);
        await f.CreaStudenteAsync("b@test.it", Piano.Base);
        using var c = await HttpHelpers.ClientLoggatoAsync(f, "b@test.it");
        var r = await c.GetAsync("/passa-a/avanzato");
        Assert.Equal("/piano?esito=non-attivo", r.Headers.Location!.ToString());
    }

    // ------------------------------------------------------------------ dove compare l'invito a passare

    [Fact]
    public async Task La_pagina_piano_dice_cosa_si_guadagna_e_quanto_costa()
    {
        using var f = Nuova();
        await f.CreaStudenteAsync("b@test.it", Piano.Base);
        using var c = await HttpHelpers.ClientLoggatoAsync(f, "b@test.it");
        var html = await TestoAsync(c, "/piano");
        Assert.Contains("Piano Base", html);
        Assert.Contains("Paghi solo la differenza: 500 €", html);
        Assert.Contains("/passa-a/avanzato", html);
    }

    [Fact]
    public async Task Chi_ha_il_piano_Pro_non_vede_inviti_a_passare()
    {
        using var f = Nuova();
        await f.CreaStudenteAsync("p@test.it", Piano.Pro);
        using var c = await HttpHelpers.ClientLoggatoAsync(f, "p@test.it");
        var piano = await (await c.GetAsync("/piano")).Content.ReadAsStringAsync();
        Assert.Contains("piano più completo", piano);
        Assert.DoesNotContain("data-upsell", piano);
        Assert.DoesNotContain("data-upsell", await (await c.GetAsync("/")).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task La_lezione_bloccata_porta_direttamente_al_pagamento_con_il_prezzo_della_differenza()
    {
        using var f = Nuova();
        await f.CreaStudenteAsync("b@test.it", Piano.Base);
        await f.WithDbAsync(async (db, _) =>
        {
            foreach (var l in db.Lezioni.Where(l => l.Numero == "3.1")) l.Pubblicata = true;
            await db.SaveChangesAsync();
            return 0;
        });
        using var c = await HttpHelpers.ClientLoggatoAsync(f, "b@test.it");

        var html = await TestoAsync(c, "/lezione/3.1");
        Assert.Contains("data-lock", html);
        Assert.Contains("/passa-a/avanzato", html);
        Assert.Contains("Paghi solo la differenza: 500 €", html);
        Assert.DoesNotContain("mailto:info@example.com?subject=Passaggio", html);   // niente più "scrivici per il passaggio"

        var modulo = await (await c.GetAsync("/modulo/3")).Content.ReadAsStringAsync();
        Assert.Contains("data-upsell-modulo", modulo);

        var home = await TestoAsync(c, "/");
        Assert.Contains("data-upsell", home);
        Assert.Contains("Con l'Avanzato apri altre 1 lezioni", home);
    }

    // ------------------------------------------------------------------ link mandato dopo la call

    [Fact]
    public async Task Il_link_con_email_la_precompila_in_Stripe_e_segnala_che_viene_da_una_call()
    {
        using var f = Nuova();
        var r = await f.NewClient().GetAsync("/acquista/avanzato?email=cliente%40azienda.it");

        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        var form = Sessione(f);
        Assert.Equal("cliente@azienda.it", form["customer_email"]);             // precompilata e bloccata nel pagamento
        Assert.Equal("price_lk_corso_avanzato", form["line_items[0][price]"]);
        Assert.Equal("Avanzato", form["metadata[piano]"]);
        Assert.Equal("link-vendita", form["metadata[creatoDa]"]);
    }

    [Theory]
    [InlineData("non-una-mail")]
    [InlineData("due@mail.it,altra@mail.it")]
    [InlineData("Nome <x@y.it>")]
    [InlineData("")]
    public async Task Un_indirizzo_non_valido_non_rompe_il_link_e_viene_ignorato(string email)
    {
        using var f = Nuova();
        var r = await f.NewClient().GetAsync("/acquista/base?email=" + Uri.EscapeDataString(email));

        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.StartsWith("https://checkout.stripe.com/", r.Headers.Location!.ToString());
        var form = Sessione(f);
        Assert.False(form.ContainsKey("customer_email"));                        // la chiederà Stripe
        Assert.Equal("vetrina", form["metadata[creatoDa]"]);
    }

    [Fact]
    public async Task L_admin_trova_il_costruttore_del_link_con_i_tre_piani()
    {
        using var f = Nuova();
        await f.CreaStudenteAsync("admin@test.it", Piano.Pro, admin: true);
        using var admin = await HttpHelpers.ClientLoggatoAsync(f, "admin@test.it");
        var html = WebUtility.HtmlDecode(await (await admin.GetAsync("/admin/pagamenti")).Content.ReadAsStringAsync());

        Assert.Contains("Link da mandare dopo la call", html);
        Assert.Contains("Genera link", html);
        foreach (var piano in new[] { "Base", "Avanzato", "Pro" }) Assert.Contains($"<option value=\"{piano}\">", html);   // i tre piani si scelgono nel costruttore
        // la copia parte dal clic nel browser (non dal server): serve lo script
        Assert.Matches(@"js/copia(\.[A-Za-z0-9_-]+)?\.js", html);
        Assert.DoesNotContain("onfocus=", html);                                   // gli eventi in linea sono bloccati dalla politica di sicurezza
    }

    // ------------------------------------------------------------------ «Vedi cosa cambia»

    [Fact]
    public async Task La_pagina_piano_confronta_i_tre_piani_evidenzia_il_tuo_e_elenca_cosa_si_sblocca()
    {
        using var f = Nuova();
        await PubblicaCatalogoAsync(f);
        await f.CreaStudenteAsync("b@test.it", Piano.Base);
        using var c = await HttpHelpers.ClientLoggatoAsync(f, "b@test.it");
        var html = await TestoAsync(c, "/piano");

        Assert.Contains("data-confronto", html);
        Assert.Contains("Confronta i piani", html);
        Assert.Contains("Il tuo piano", html);                                   // etichetta sul Base
        Assert.Contains("Hai già questo piano", html);
        Assert.Contains("+ 500 €", html);                                        // Avanzato: la differenza, non il prezzo pieno
        Assert.Contains("+ 1.000 €", html);                                      // Pro dal Base
        Assert.Contains("/passa-a/avanzato", html);
        Assert.Contains("/passa-a/pro", html);
        Assert.Contains("Lezioni per modulo", html);
        Assert.Contains("Lezioni in tutto", html);
        Assert.Contains("Sessioni 1-to-1", html);
        Assert.Contains("col-now", html);                                        // colonna del piano attuale evidenziata
        // elenco delle lezioni che si sbloccano, con i titoli veri
        Assert.Contains("Cosa sblocchi con il piano Avanzato", html);
        Assert.Contains("Automazione email", html);
    }

    [Fact]
    public async Task Da_Avanzato_il_confronto_segna_il_Base_come_incluso_e_propone_solo_il_Pro()
    {
        using var f = Nuova();
        await f.CreaStudenteAsync("a@test.it", Piano.Avanzato);
        using var c = await HttpHelpers.ClientLoggatoAsync(f, "a@test.it");
        var html = await TestoAsync(c, "/piano");

        Assert.Contains("Già incluso nel tuo piano", html);
        Assert.Contains("/passa-a/pro", html);
        Assert.DoesNotContain("/passa-a/avanzato", html);
        Assert.DoesNotContain("/passa-a/base", html);
        Assert.Contains("+ 500 €", html);
        Assert.DoesNotContain("Cosa sblocchi con il piano Avanzato", html);       // già suo
    }

    [Fact]
    public async Task Le_bozze_non_entrano_nei_conteggi_ne_negli_elenchi_pubblici_finche_non_sono_pubblicate()
    {
        using var f = Nuova();
        await PubblicaCatalogoAsync(f);
        await f.CreaStudenteAsync("b@test.it", Piano.Base);
        using var c = await HttpHelpers.ClientLoggatoAsync(f, "b@test.it");

        var vetrina = await TestoAsync(f.NewClient(), "/acquista");
        var piano = await TestoAsync(c, "/piano");
        Assert.DoesNotContain("Vendita avanzata", vetrina);                       // il modulo V esiste ma è solo bozza
        Assert.DoesNotContain("Offerta e prezzo a valore", piano);
        Assert.DoesNotContain("Deploy con Docker", piano);                         // la 4.3 rimandata non conta

        // si pubblica la V.1: da quel momento compare nella tabella e in «cosa sblocchi»
        await f.WithDbAsync(async (db, _) => { db.Lezioni.Single(l => l.Numero == "V.1").Pubblicata = true; await db.SaveChangesAsync(); return 0; });
        Assert.Contains("Vendita avanzata", await TestoAsync(f.NewClient(), "/acquista"));
        Assert.Contains("Offerta e prezzo a valore", await TestoAsync(c, "/piano"));
    }

    [Fact]
    public async Task Il_totale_per_piano_conta_solo_le_lezioni_pubblicate()
    {
        using var f = Nuova();
        await PubblicaCatalogoAsync(f);
        var attese = await f.WithDbAsync((db, _) => db.Lezioni.Where(l => l.Pubblicata).GroupBy(l => l.PianoMinimo).Select(g => new { P = g.Key, N = g.Count() }).ToListAsync());
        var base_ = attese.Where(x => x.P <= Piano.Base).Sum(x => x.N);
        var avanz = attese.Where(x => x.P <= Piano.Avanzato).Sum(x => x.N);
        var o = await f.Services.CreateScope().ServiceProvider.GetRequiredService<GECO.Corso.Web.Services.OffertaService>().LeggiAsync();

        Assert.Equal(base_, o.Totale(Piano.Base));
        Assert.Equal(avanz, o.Totale(Piano.Avanzato));
        Assert.Equal(avanz, o.Totale(Piano.Pro));
        Assert.DoesNotContain(o.Moduli, m => m.Codice == "V");
    }
}
