using System.Net;
using GECO.Corso.Domain.Entities;
using GECO.Corso.Domain.Enums;
using GECO.Corso.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GECO.Corso.IntegrationTests.Billing;

/// <summary>Abbandoni, carte rifiutate e rate non incassate si registrano per l'admin, senza toccare gli accessi.</summary>
public class PagamentiFallitiTests
{
    private static CorsoWebApplicationFactory Nuova() { var f = new CorsoWebApplicationFactory { StripeAbilitato = true }; _ = f.NewClient(); return f; }

    private static string SessioneScaduta(string id, string? email, string app = "corso", string piano = "Base", long importo = 29700)
        => "{\"id\":\"" + id + "\",\"object\":\"checkout.session\",\"mode\":\"payment\",\"amount_total\":" + importo + ",\"currency\":\"eur\","
         + (email is null ? "" : "\"customer_details\":{\"email\":\"" + email + "\"},")
         + "\"metadata\":{\"app\":\"" + app + "\",\"piano\":\"" + piano + "\"},\"payment_status\":\"unpaid\",\"status\":\"expired\"}";

    private static string Intento(string id, string app = "corso", string codice = "card_declined", string declino = "insufficient_funds")
        => "{\"id\":\"" + id + "\",\"object\":\"payment_intent\",\"amount\":29700,\"currency\":\"eur\",\"metadata\":{\"app\":\"" + app + "\",\"piano\":\"Base\"},"
         + "\"last_payment_error\":{\"code\":\"" + codice + "\",\"decline_code\":\"" + declino + "\",\"message\":\"Your card has insufficient funds.\",\"charge\":\"ch_" + id + "\","
         + "\"payment_method\":{\"type\":\"card\",\"billing_details\":{\"email\":\"carta@cliente.it\"}}}}";

    private static string SessionePagata(string id, string email, string piano = "Base")
        => "{\"id\":\"" + id + "\",\"object\":\"checkout.session\",\"mode\":\"payment\",\"amount_total\":29700,\"currency\":\"eur\",\"payment_intent\":\"pi_" + id + "\","
         + "\"customer_details\":{\"email\":\"" + email + "\",\"name\":\"Mario Rossi\"},\"metadata\":{\"app\":\"corso\",\"piano\":\"" + piano + "\"},"
         + "\"payment_status\":\"paid\",\"status\":\"complete\"}";

    private static async Task ConsegnaAsync(CorsoWebApplicationFactory f, string evt, string tipo, string oggetto)
        => Assert.Equal(HttpStatusCode.OK, (await Webhook.InviaAsync(f.NewClient(), Webhook.Evento(evt, tipo, oggetto))).StatusCode);

    private static Task<List<TentativoPagamento>> Elenco(CorsoWebApplicationFactory f) => f.WithDbAsync((db, _) => db.TentativiPagamento.AsNoTracking().ToListAsync());

    [Fact]
    public async Task Una_sessione_scaduta_si_registra_come_abbandono_una_volta_sola()
    {
        using var f = Nuova();
        await ConsegnaAsync(f, "evt_1", "checkout.session.expired", SessioneScaduta("cs_1", "lei@cliente.it"));
        await ConsegnaAsync(f, "evt_1", "checkout.session.expired", SessioneScaduta("cs_1", "lei@cliente.it"));    // Stripe lo rimanda
        await ConsegnaAsync(f, "evt_2", "checkout.session.expired", SessioneScaduta("cs_1", "lei@cliente.it"));    // altro evento, stessa sessione

        var t = Assert.Single(await Elenco(f));
        Assert.Equal((TipoTentativo.Abbandonato, "lei@cliente.it", Piano.Base, 29700L), (t.Tipo, t.Email, t.Piano, t.ImportoCentesimi));
        Assert.Null(t.RisoltoIl);
    }

    [Fact]
    public async Task Le_sessioni_scadute_di_altre_app_dello_stesso_account_si_ignorano()
    {
        using var f = Nuova();
        await ConsegnaAsync(f, "evt_1", "checkout.session.expired", SessioneScaduta("cs_x", "x@altro.it", app: "altra"));
        Assert.Empty(await Elenco(f));
    }

    [Fact]
    public async Task Un_abbandono_senza_email_si_registra_ma_resta_anonimo()
    {
        using var f = Nuova();
        await ConsegnaAsync(f, "evt_1", "checkout.session.expired", SessioneScaduta("cs_1", null));
        Assert.Null(Assert.Single(await Elenco(f)).Email);
    }

    [Fact]
    public async Task Una_carta_rifiutata_si_registra_con_il_motivo_in_italiano()
    {
        using var f = Nuova();
        await ConsegnaAsync(f, "evt_1", "payment_intent.payment_failed", Intento("pi_1"));
        await ConsegnaAsync(f, "evt_2", "payment_intent.payment_failed", Intento("pi_1"));            // stesso addebito rimandato

        var t = Assert.Single(await Elenco(f));
        Assert.Equal((TipoTentativo.Rifiutato, "carta@cliente.it", "card", "Fondi insufficienti"), (t.Tipo, t.Email, t.Metodo, t.Motivo));
        Assert.Equal("insufficient_funds", t.Codice);
    }

    [Fact]
    public async Task Un_pagamento_rifiutato_di_un_altra_app_si_ignora()
    {
        using var f = Nuova();
        await ConsegnaAsync(f, "evt_1", "payment_intent.payment_failed", Intento("pi_9", app: "altra"));
        Assert.Empty(await Elenco(f));
    }

    [Fact]
    public async Task Se_il_cliente_poi_paga_lo_stesso_piano_il_tentativo_non_e_piu_da_recuperare()
    {
        using var f = Nuova();
        await ConsegnaAsync(f, "evt_1", "checkout.session.expired", SessioneScaduta("cs_1", "lei@cliente.it"));
        await ConsegnaAsync(f, "evt_2", "checkout.session.expired", SessioneScaduta("cs_2", "altra@cliente.it"));
        Assert.All(await Elenco(f), t => Assert.Null(t.RisoltoIl));

        await ConsegnaAsync(f, "evt_3", "checkout.session.completed", SessionePagata("cs_3", "Lei@Cliente.it"));      // maiuscole diverse: è la stessa persona

        var righe = await Elenco(f);
        Assert.NotNull(righe.Single(t => t.Email == "lei@cliente.it").RisoltoIl);
        Assert.Null(righe.Single(t => t.Email == "altra@cliente.it").RisoltoIl);
    }

    [Fact]
    public async Task Un_abbandono_arrivato_dopo_il_pagamento_della_stessa_sessione_non_si_registra()
    {
        using var f = Nuova();
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", SessionePagata("cs_1", "lei@cliente.it"));
        await ConsegnaAsync(f, "evt_2", "checkout.session.expired", SessioneScaduta("cs_1", "lei@cliente.it"));
        Assert.Empty(await Elenco(f));
    }

    [Fact]
    public async Task Una_rata_non_incassata_si_registra_e_non_ripete_lo_stesso_tentativo()
    {
        using var f = Nuova();
        var sessione = "{\"id\":\"cs_r\",\"object\":\"checkout.session\",\"mode\":\"subscription\",\"amount_total\":13000,\"currency\":\"eur\",\"customer\":\"cus_1\",\"subscription\":\"sub_1\","
                     + "\"customer_details\":{\"email\":\"a@cliente.it\",\"name\":\"Mario Rossi\"},"
                     + "\"metadata\":{\"app\":\"corso\",\"tipo\":\"rate\",\"piano\":\"Avanzato\",\"rate\":\"12\",\"rata\":\"13000\",\"creatoDa\":\"link-firmato\"},\"payment_status\":\"paid\",\"status\":\"complete\"}";
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", sessione);
        var fattura = "{\"id\":\"in_2\",\"object\":\"invoice\",\"amount_due\":13000,\"currency\":\"eur\",\"attempt_count\":1,\"billing_reason\":\"subscription_cycle\",\"subscription\":\"sub_1\"}";
        await ConsegnaAsync(f, "evt_2", "invoice.payment_failed", fattura);
        await ConsegnaAsync(f, "evt_3", "invoice.payment_failed", fattura.Replace("\"attempt_count\":1", "\"attempt_count\":2"));

        var righe = await Elenco(f);
        Assert.Equal(2, righe.Count);                                                             // un tentativo per ogni riprova di Stripe
        Assert.All(righe, t => Assert.Equal((TipoTentativo.RataRifiutata, "a@cliente.it", Piano.Avanzato), (t.Tipo, t.Email, t.Piano)));
    }

    [Fact]
    public async Task Il_pannello_pagamenti_mostra_la_sezione_dei_pagamenti_non_riusciti()
    {
        using var f = Nuova();
        await ConsegnaAsync(f, "evt_1", "checkout.session.expired", SessioneScaduta("cs_1", "lei@cliente.it"));
        var admin = f.Services.GetRequiredService<GECO.Corso.Web.Services.AdminService>();
        var r = Assert.Single(await admin.ListaTentativiAsync());
        Assert.Equal("lei@cliente.it", r.Email);
        await admin.SegnaTentativoGestitoAsync(r.Id);
        Assert.True(Assert.Single(await Elenco(f)).Gestito);
    }
}
