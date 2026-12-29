using GECO.Corso.Domain.Enums;
using GECO.Corso.IntegrationTests.Infrastructure;
using GECO.Corso.Web.Billing;
using GECO.Corso.Web.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GECO.Corso.IntegrationTests.Billing;

public class StripeCheckoutTests
{
    [Theory]
    [InlineData(Piano.Base, "price_lk_corso_base")]
    [InlineData(Piano.Avanzato, "price_lk_corso_avanzato")]
    [InlineData(Piano.Pro, "price_lk_corso_pro")]
    public async Task La_sessione_chiesta_a_Stripe_e_un_pagamento_singolo_con_il_prezzo_giusto(Piano piano, string prezzoAtteso)
    {
        using var f = new CorsoWebApplicationFactory { StripeAbilitato = true };
        _ = f.NewClient();
        var admin = f.Services.GetRequiredService<AdminService>();

        var (link, errore) = await admin.CreaLinkPagamentoAsync("studente@test.it", piano);

        Assert.Null(errore);
        Assert.NotNull(link);
        Assert.StartsWith("https://checkout.stripe.com/", link!.Url);
        Assert.Equal("cs_test_finta", link.SessionId);

        // prima la ricerca del prezzo per lookup key, poi la sessione
        var (pathPrezzi, _) = f.StripeHttp.Richieste[0];
        Assert.Equal("/v1/prices", pathPrezzi);
        var (path, form) = f.StripeHttp.Richieste.Single(r => r.Path == "/v1/checkout/sessions");
        Assert.Equal("/v1/checkout/sessions", path);
        Assert.Equal("payment", form["mode"]);                              // pagamento singolo, non abbonamento
        Assert.Equal(prezzoAtteso, form["line_items[0][price]"]);
        Assert.Equal("1", form["line_items[0][quantity]"]);
        Assert.Equal("studente@test.it", form["customer_email"]);
        Assert.Equal("it", form["locale"]);
        Assert.Equal("corso", form["metadata[app]"]);                       // il webhook riconosce così i nostri pagamenti
        Assert.Equal(piano.ToString(), form["metadata[piano]"]);
        Assert.Equal("admin", form["metadata[creatoDa]"]);
        Assert.Equal("CORSO AI", form["payment_intent_data[statement_descriptor_suffix]"]);
        // la casella dei termini è spenta di default: Stripe la rifiuta se nel Dashboard non c'è l'URL dei termini
        Assert.DoesNotContain(form.Keys, k => k.StartsWith("consent_collection"));
        Assert.StartsWith("https://corso.test/pagamento/ricevuto", form["success_url"]);
        Assert.Contains("{CHECKOUT_SESSION_ID}", form["success_url"]);
        Assert.Equal("https://corso.test/pagamento/annullato", form["cancel_url"]);

        // niente metodo salvato: Klarna "Paga in 3" resta disponibile dopo il 20/11/2026
        Assert.DoesNotContain(form.Keys, k => k.Contains("setup_future_usage"));
        // metodi dinamici dal Dashboard: nessuna lista fissa
        Assert.DoesNotContain(form.Keys, k => k.StartsWith("payment_method_types"));
        // il link scade dopo 24 ore
        var scade = DateTimeOffset.FromUnixTimeSeconds(long.Parse(form["expires_at"])).UtcDateTime;
        // Stripe esige una scadenza STRETTAMENTE inferiore a 24 ore (scoperto con Stripe vero): 23 h 55 min
        Assert.InRange((scade - DateTime.UtcNow).TotalHours, 23.5, 23.99);
        Assert.InRange((link.ScadeIl - DateTime.UtcNow).TotalHours, 23.5, 23.99);

        Assert.True(await f.WithDbAsync((db, _) => db.Eventi.AnyAsync(e => e.Tipo == TipoEvento.LinkPagamentoCreato)));
    }

    [Fact]
    public async Task Con_RequireTerms_la_sessione_chiede_la_casella_dei_termini()
    {
        using var f = new CorsoWebApplicationFactory { StripeAbilitato = true };
        _ = f.NewClient();
        f.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<StripeOptions>>().Value.RequireTerms = true;
        await f.Services.GetRequiredService<AdminService>().CreaLinkPagamentoAsync("a@test.it", Piano.Base);
        Assert.Equal("required", f.StripeHttp.Richieste.Single(r => r.Path == "/v1/checkout/sessions").Form["consent_collection[terms_of_service]"]);
    }

    [Fact]
    public async Task Se_l_email_e_di_uno_studente_esistente_lo_studenteId_va_nei_metadata()
    {
        using var f = new CorsoWebApplicationFactory { StripeAbilitato = true };
        _ = f.NewClient();
        var s = await f.CreaStudenteAsync("a@test.it", Piano.Base);
        await f.Services.GetRequiredService<AdminService>().CreaLinkPagamentoAsync("a@test.it", Piano.Pro);
        Assert.Equal(s.Id.ToString(), f.StripeHttp.Richieste.Single(r => r.Path == "/v1/checkout/sessions").Form["metadata[studenteId]"]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("non-un-email")]
    [InlineData("a@")]
    public async Task Email_non_valida_non_chiama_Stripe(string email)
    {
        using var f = new CorsoWebApplicationFactory { StripeAbilitato = true };
        _ = f.NewClient();
        var (link, errore) = await f.Services.GetRequiredService<AdminService>().CreaLinkPagamentoAsync(email, Piano.Base);
        Assert.Null(link);
        Assert.NotNull(errore);
        Assert.Empty(f.StripeHttp.Richieste);
    }

    [Fact]
    public async Task Con_i_pagamenti_spenti_si_spiega_perche_e_non_si_chiama_Stripe()
    {
        using var f = new CorsoWebApplicationFactory(); // DisabledBillingService
        _ = f.NewClient();
        var admin = f.Services.GetRequiredService<AdminService>();
        Assert.False(admin.PagamentiAbilitati);
        var (link, errore) = await admin.CreaLinkPagamentoAsync("a@test.it", Piano.Base);
        Assert.Null(link);
        Assert.Contains("non sono abilitati", errore);
        Assert.Empty(f.StripeHttp.Richieste);
    }

    [Fact]
    public async Task Il_prezzo_si_cerca_per_lookup_key_e_si_tiene_in_memoria()
    {
        using var f = new CorsoWebApplicationFactory { StripeAbilitato = true };
        _ = f.NewClient();
        var admin = f.Services.GetRequiredService<AdminService>();

        await admin.CreaLinkPagamentoAsync("a@test.it", Piano.Pro);
        await admin.CreaLinkPagamentoAsync("b@test.it", Piano.Pro);
        await admin.CreaLinkPagamentoAsync("c@test.it", Piano.Base);

        // una sola ricerca per piano, non una per ogni link
        Assert.Equal(2, f.StripeHttp.Richieste.Count(r => r.Path == "/v1/prices"));
        Assert.Equal(3, f.StripeHttp.Richieste.Count(r => r.Path == "/v1/checkout/sessions"));
    }

    [Fact]
    public async Task Se_su_Stripe_manca_il_prezzo_l_errore_dice_come_crearlo()
    {
        using var f = new CorsoWebApplicationFactory { StripeAbilitato = true };
        f.StripeHttp.PrezziNoti.Remove("corso_pro");
        _ = f.NewClient();
        var (link, errore) = await f.Services.GetRequiredService<AdminService>().CreaLinkPagamentoAsync("a@test.it", Piano.Pro);
        Assert.Null(link);
        Assert.Contains("corso_pro", errore);
        Assert.Contains("Stripe:Prices:Pro", errore);
        Assert.DoesNotContain(f.StripeHttp.Richieste, r => r.Path == "/v1/checkout/sessions"); // nessuna sessione creata
    }

    [Fact]
    public async Task Un_id_di_prezzo_in_configurazione_ha_la_precedenza_sulla_lookup_key()
    {
        using var f = new CorsoWebApplicationFactory { StripeAbilitato = true };
        _ = f.NewClient();
        f.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<StripeOptions>>().Value.Prices.Base = "price_fisso_123";
        await f.Services.GetRequiredService<AdminService>().CreaLinkPagamentoAsync("a@test.it", Piano.Base);
        Assert.DoesNotContain(f.StripeHttp.Richieste, r => r.Path == "/v1/prices");
        Assert.Equal("price_fisso_123", f.StripeHttp.Richieste.Single().Form["line_items[0][price]"]);
    }

    [Fact]
    public async Task Le_pagine_admin_dei_pagamenti_sono_riservate_e_la_pagina_pagamento_ricevuto_e_pubblica()
    {
        using var f = new CorsoWebApplicationFactory { StripeAbilitato = true };
        await f.CreaStudenteAsync("admin@test.it", Piano.Pro, admin: true);
        await f.CreaStudenteAsync("s@test.it", Piano.Pro);

        Assert.Equal(System.Net.HttpStatusCode.Redirect, (await f.NewClient().GetAsync("/admin/pagamenti")).StatusCode);
        var stud = await HttpHelpers.ClientLoggatoAsync(f, "s@test.it");
        Assert.Contains("/accesso-negato", (await stud.GetAsync("/admin/pagamenti")).Headers.Location!.ToString());
        var adm = await HttpHelpers.ClientLoggatoAsync(f, "admin@test.it");
        Assert.Equal(System.Net.HttpStatusCode.OK, (await adm.GetAsync("/admin/pagamenti")).StatusCode);

        var ok = await f.NewClient().GetAsync("/pagamento/ricevuto?session_id=cs_x");
        Assert.Equal(System.Net.HttpStatusCode.OK, ok.StatusCode);
        Assert.Contains("Pagamento ricevuto", await ok.Content.ReadAsStringAsync());
        Assert.Equal(System.Net.HttpStatusCode.OK, (await f.NewClient().GetAsync("/pagamento/annullato")).StatusCode);
    }

    [Fact]
    public async Task Il_KPI_conta_i_pagamenti_da_rivedere_e_si_puo_segnare_come_visto()
    {
        using var f = new CorsoWebApplicationFactory { StripeAbilitato = true };
        _ = f.NewClient();
        await f.CreaStudenteAsync("a@test.it", Piano.Pro);
        var payload = Webhook.Evento("evt_1", "checkout.session.completed", Webhook.Sessione("cs_1", "a@test.it", "Base")); // già Pro: da rivedere
        await Webhook.InviaAsync(f.NewClient(), payload);

        var admin = f.Services.GetRequiredService<AdminService>();
        Assert.Equal(1, (await admin.KpiAsync()).PagamentiDaRivedere);
        var riga = Assert.Single(await admin.ListaPagamentiAsync());
        Assert.True(riga.DaRivedere);
        await admin.SegnaPagamentoRivistoAsync(riga.Id);
        Assert.Equal(0, (await admin.KpiAsync()).PagamentiDaRivedere);
    }
}

public class StripeOptionsTests
{
    [Fact]
    public void Chiave_live_e_rifiutata_di_default()
    {
        Assert.Throws<InvalidOperationException>(() => new StripeOptions { Enabled = true, SecretKey = "sk_live_abc" }.Validate());
        Assert.Throws<InvalidOperationException>(() => new StripeOptions { Enabled = true, SecretKey = "rk_live_abc" }.Validate());
    }

    [Fact]
    public void Chiave_di_test_o_pagamenti_spenti_vanno_bene()
    {
        new StripeOptions { Enabled = true, SecretKey = "sk_test_abc" }.Validate();
        new StripeOptions { Enabled = false, SecretKey = "sk_live_abc" }.Validate(); // spento: non si usa
        new StripeOptions { Enabled = true, SecretKey = "sk_live_abc", AllowLiveKeys = true }.Validate(); // solo con consenso esplicito
    }

    [Fact]
    public void Un_prezzo_per_ogni_piano_e_lookup_key_di_default()
    {
        var o = new StripeOptions { Prices = new StripePricesOptions { Base = "p1", Avanzato = "p2", Pro = "p3" } };
        Assert.Equal("p1", o.PriceFor(Piano.Base));
        Assert.Equal("p2", o.PriceFor(Piano.Avanzato));
        Assert.Equal("p3", o.PriceFor(Piano.Pro));
        Assert.Equal("corso_base", new StripeOptions().LookupKeyFor(Piano.Base));
        Assert.Equal("corso_avanzato", new StripeOptions().LookupKeyFor(Piano.Avanzato));
        Assert.Equal("corso_pro", new StripeOptions().LookupKeyFor(Piano.Pro));
        Assert.Equal("", new StripeOptions().PriceFor(Piano.Base)); // nessun id fisso: si usa la lookup key
    }
}
