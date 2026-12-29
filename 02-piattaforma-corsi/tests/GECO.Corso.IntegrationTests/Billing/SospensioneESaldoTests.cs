using System.Net;
using GECO.Corso.Domain.Entities;
using GECO.Corso.Domain.Enums;
using GECO.Corso.IntegrationTests.Infrastructure;
using GECO.Corso.Web.Billing;
using GECO.Corso.Web.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GECO.Corso.IntegrationTests.Billing;

/// <summary>Rata non pagata = accesso sospeso subito e riattivato al pagamento; saldo anticipato del residuo online, da link, dal profilo o con bonifico.</summary>
public class SospensioneESaldoTests
{
    private static CorsoWebApplicationFactory Nuova() { var f = new CorsoWebApplicationFactory { StripeAbilitato = true }; _ = f.NewClient(); return f; }

    private static string SessioneRate(string id, string email, string sub = "sub_1", int rate = 12, long rata = 13000)
        => "{\"id\":\"" + id + "\",\"object\":\"checkout.session\",\"mode\":\"subscription\",\"amount_total\":" + rata + ",\"currency\":\"eur\","
         + "\"customer\":\"cus_1\",\"subscription\":\"" + sub + "\",\"customer_details\":{\"email\":\"" + email + "\",\"name\":\"Mario Rossi\"},"
         + "\"metadata\":{\"app\":\"corso\",\"tipo\":\"rate\",\"piano\":\"Avanzato\",\"rate\":\"" + rate + "\",\"rata\":\"" + rata + "\",\"creatoDa\":\"link-firmato\"},"
         + "\"payment_status\":\"paid\",\"status\":\"complete\"}";

    private static string SessioneSaldo(string id, string email, string sub, long importo)
        => "{\"id\":\"" + id + "\",\"object\":\"checkout.session\",\"mode\":\"payment\",\"amount_total\":" + importo + ",\"currency\":\"eur\","
         + "\"payment_intent\":\"pi_" + id + "\",\"customer_details\":{\"email\":\"" + email + "\",\"name\":\"Mario Rossi\"},"
         + "\"metadata\":{\"app\":\"corso\",\"tipo\":\"saldo\",\"piano\":\"Avanzato\",\"annullaAbbonamento\":\"" + sub + "\",\"rateResidue\":\"11\",\"creatoDa\":\"saldo\"},"
         + "\"payment_status\":\"paid\",\"status\":\"complete\"}";

    private static string Fattura(string id, string sub = "sub_1", long importo = 13000)
        => "{\"id\":\"" + id + "\",\"object\":\"invoice\",\"amount_paid\":" + importo + ",\"currency\":\"eur\",\"billing_reason\":\"subscription_cycle\",\"subscription\":\"" + sub + "\"}";

    private static async Task ConsegnaAsync(CorsoWebApplicationFactory f, string evt, string tipo, string oggetto)
        => Assert.Equal(HttpStatusCode.OK, (await Webhook.InviaAsync(f.NewClient(), Webhook.Evento(evt, tipo, oggetto))).StatusCode);

    private static List<GECO.Corso.Infrastructure.Mailing.MailMessageData> Per(CorsoWebApplicationFactory f, string inizio) => f.Mail.Sent.Where(m => m.Subject.StartsWith(inizio)).ToList();
    private static Task<Studente> Utente(CorsoWebApplicationFactory f, string email) => f.WithDbAsync((db, _) => db.Users.AsNoTracking().SingleAsync(x => x.Email == email));
    private static string Codice(CorsoWebApplicationFactory f, OrdineLink o) => f.Services.GetRequiredService<LinkFirmatoService>().Crea(o, TimeSpan.FromDays(7));

    // ================================================================== sospensione e riattivazione

    [Fact]
    public async Task Quando_la_rata_viene_pagata_l_accesso_si_riattiva_da_solo()
    {
        using var f = Nuova();
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", SessioneRate("cs_r", "a@cliente.it"));
        await ConsegnaAsync(f, "evt_2", "invoice.payment_failed", Fattura("in_2"));
        Assert.Equal(StatoStudente.Sospeso, (await Utente(f, "a@cliente.it")).Stato);

        await ConsegnaAsync(f, "evt_3", "invoice.paid", Fattura("in_2"));            // Stripe riprova e la rata passa

        Assert.Equal(StatoStudente.Attivo, (await Utente(f, "a@cliente.it")).Stato);
        var ab = await f.WithDbAsync((db, _) => db.Abbonamenti.AsNoTracking().SingleAsync());
        Assert.Equal((2, false, false), (ab.RatePagate, ab.SospesoPerRata, ab.DaRivedere));
        Assert.Single(Per(f, "Accesso riattivato"));
        Assert.True(await f.WithDbAsync((db, _) => db.Eventi.AnyAsync(e => e.Tipo == TipoEvento.Riattivato)));
    }

    [Fact]
    public async Task Piu_avvisi_di_rata_fallita_non_mandano_due_email_al_cliente()
    {
        using var f = Nuova();
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", SessioneRate("cs_r", "a@cliente.it"));
        await ConsegnaAsync(f, "evt_2", "invoice.payment_failed", Fattura("in_2"));
        await ConsegnaAsync(f, "evt_3", "invoice.payment_failed", Fattura("in_2"));      // secondo tentativo di Stripe, fallito di nuovo
        Assert.Single(Per(f, "Rata non pagata: accesso sospeso"));
    }

    [Fact]
    public async Task Una_sospensione_fatta_a_mano_non_viene_riattivata_dal_pagamento_di_una_rata()
    {
        using var f = Nuova();
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", SessioneRate("cs_r", "a@cliente.it"));
        await f.WithDbAsync(async (db, _) => { (await db.Users.SingleAsync(x => x.Email == "a@cliente.it")).Stato = StatoStudente.Sospeso; await db.SaveChangesAsync(); return 0; });

        await ConsegnaAsync(f, "evt_2", "invoice.payment_failed", Fattura("in_2"));      // era già sospeso a mano: nessun flag
        await ConsegnaAsync(f, "evt_3", "invoice.paid", Fattura("in_2"));

        Assert.False((await f.WithDbAsync((db, _) => db.Abbonamenti.AsNoTracking().SingleAsync())).SospesoPerRata);
        Assert.Equal(StatoStudente.Sospeso, (await Utente(f, "a@cliente.it")).Stato);
        Assert.Empty(Per(f, "Accesso riattivato"));
    }

    // ================================================================== saldo online

    [Fact]
    public async Task Il_link_per_saldare_apre_un_pagamento_del_residuo_calcolato_dal_server()
    {
        using var f = Nuova();
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", SessioneRate("cs_r", "a@cliente.it"));      // 12 rate da 130, 1 pagata
        var codice = Codice(f, new OrdineLink(TipoOrdine.Saldo, Piano.Avanzato, null, 0, "a@cliente.it", "sub_1"));
        var r = await f.NewClient().GetAsync("/ordine/" + codice);
        Assert.StartsWith("https://checkout.stripe.com/", r.Headers.Location!.ToString());
        var s = f.StripeHttp.Richieste.Single(x => x.Path == "/v1/checkout/sessions").Form;
        Assert.Equal("payment", s["mode"]);
        Assert.Equal((11 * 13000).ToString(), s["line_items[0][price_data][unit_amount]"]);    // 11 rate che mancano
        Assert.Equal("saldo", s["metadata[tipo]"]);
        Assert.Equal("sub_1", s["metadata[annullaAbbonamento]"]);
    }

    [Fact]
    public async Task Un_link_di_saldo_non_funziona_se_non_resta_niente_da_pagare()
    {
        using var f = Nuova();
        var r = await f.NewClient().GetAsync("/ordine/" + Codice(f, new OrdineLink(TipoOrdine.Saldo, Piano.Avanzato, null, 0, "a@cliente.it", "sub_inesistente")));
        Assert.Equal("/acquista?esito=link-non-valido", r.Headers.Location!.ToString());
        Assert.Empty(f.StripeHttp.Richieste.Where(x => x.Path == "/v1/checkout/sessions"));
    }

    [Fact]
    public void Il_link_di_saldo_si_legge_solo_con_un_id_di_abbonamento_e_senza_sconto()
    {
        using var f = Nuova();
        var s = f.Services.GetRequiredService<LinkFirmatoService>();
        Assert.Equal(TipoOrdine.Saldo, s.Verifica(s.Crea(new OrdineLink(TipoOrdine.Saldo, Piano.Base, null, 0, null, "sub_9"), TimeSpan.FromDays(1)))!.Tipo);
        Assert.Null(s.Verifica(s.Crea(new OrdineLink(TipoOrdine.Saldo, Piano.Base, null, 0, null, "qualcosa"), TimeSpan.FromDays(1))));
        Assert.Null(s.Verifica(s.Crea(new OrdineLink(TipoOrdine.Saldo, Piano.Base, null, 500, null, "sub_9"), TimeSpan.FromDays(1))));
    }

    [Fact]
    public async Task Il_saldo_pagato_chiude_l_abbonamento_apre_tutto_e_non_si_applica_due_volte()
    {
        using var f = Nuova();
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", SessioneRate("cs_r", "a@cliente.it"));
        await ConsegnaAsync(f, "evt_2", "invoice.payment_failed", Fattura("in_2"));           // sospeso per rata...
        await ConsegnaAsync(f, "evt_3", "checkout.session.completed", SessioneSaldo("cs_s", "a@cliente.it", "sub_1", 143000));   // ...e poi salda

        var ab = await f.WithDbAsync((db, _) => db.Abbonamenti.AsNoTracking().SingleAsync());
        Assert.Equal((StatoAbbonamento.Completato, 12, false), (ab.Stato, ab.RatePagate, ab.SospesoPerRata));
        Assert.Equal("sub_1", Assert.Single(f.Abbonamenti.Annullati));                         // niente più rate
        Assert.Equal(StatoStudente.Attivo, (await Utente(f, "a@cliente.it")).Stato);          // riattivato dal saldo
        var p = await f.WithDbAsync((db, _) => db.Pagamenti.AsNoTracking().SingleAsync(x => x.Tipo == TipoPagamento.Saldo));
        Assert.Equal((143000L, StatoPagamento.Pagato), (p.ImportoCentesimi, p.Stato));

        await ConsegnaAsync(f, "evt_4", "checkout.session.completed", SessioneSaldo("cs_s", "a@cliente.it", "sub_1", 143000));   // stessa sessione: nessun effetto doppio
        Assert.Equal(1, await f.WithDbAsync((db, _) => db.Pagamenti.CountAsync(x => x.Tipo == TipoPagamento.Saldo)));
    }

    [Fact]
    public async Task Lo_studente_vede_il_residuo_e_il_suo_pulsante_apre_il_pagamento_del_saldo()
    {
        using var f = Nuova();
        await f.CreaStudenteAsync("a@cliente.it", Piano.Avanzato);
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", SessioneRate("cs_r", "a@cliente.it"));
        using var c = await HttpHelpers.ClientLoggatoAsync(f, "a@cliente.it");

        var pagina = WebUtility.HtmlDecode(await (await c.GetAsync("/piano")).Content.ReadAsStringAsync());
        Assert.Contains("data-saldo", pagina);
        Assert.Contains("11 che mancano", pagina);

        var r = await c.GetAsync("/saldo");
        Assert.StartsWith("https://checkout.stripe.com/", r.Headers.Location!.ToString());
        Assert.Equal((11 * 13000).ToString(), f.StripeHttp.Richieste.Single(x => x.Path == "/v1/checkout/sessions").Form["line_items[0][price_data][unit_amount]"]);
    }

    // ================================================================== saldo con bonifico (admin)

    [Fact]
    public async Task Segnare_il_saldo_a_mano_annulla_l_abbonamento_registra_il_pagamento_e_riattiva()
    {
        using var f = Nuova();
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", SessioneRate("cs_r", "a@cliente.it"));
        await ConsegnaAsync(f, "evt_2", "invoice.payment_failed", Fattura("in_2"));
        var id = (await f.WithDbAsync((db, _) => db.Abbonamenti.AsNoTracking().SingleAsync())).Id;

        var esito = await f.Services.GetRequiredService<AdminService>().SegnaSaldatoAsync(id);

        Assert.True(esito.Ok, esito.Messaggio);
        Assert.Equal("sub_1", Assert.Single(f.Abbonamenti.Annullati));
        var ab = await f.WithDbAsync((db, _) => db.Abbonamenti.AsNoTracking().SingleAsync());
        Assert.Equal((StatoAbbonamento.Completato, 12), (ab.Stato, ab.RatePagate));
        var p = await f.WithDbAsync((db, _) => db.Pagamenti.AsNoTracking().SingleAsync(x => x.Tipo == TipoPagamento.Saldo));
        Assert.Equal((143000L, "bonifico"), (p.ImportoCentesimi, p.Metodo));
        Assert.Equal(StatoStudente.Attivo, (await Utente(f, "a@cliente.it")).Stato);

        // una seconda volta non rifà nulla
        Assert.False((await f.Services.GetRequiredService<AdminService>().SegnaSaldatoAsync(id)).Ok);
    }
}
