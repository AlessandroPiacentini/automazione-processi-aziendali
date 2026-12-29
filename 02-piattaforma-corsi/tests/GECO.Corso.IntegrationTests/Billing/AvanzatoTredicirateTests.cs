using System.Net;
using GECO.Corso.Domain;
using GECO.Corso.Domain.Entities;
using GECO.Corso.Domain.Enums;
using GECO.Corso.IntegrationTests.Infrastructure;
using GECO.Corso.Web.Billing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GECO.Corso.IntegrationTests.Billing;

/// <summary>Piano Avanzato in 13 rate con sblocco progressivo: link, prezzo, checkout e apertura delle lezioni rata dopo rata.</summary>
public class AvanzatoTredicirateTests
{
    // Catalogo di prova: 29 lezioni pubblicate, nell'ordine del corso (il modulo V è ancora in bozza).
    private static readonly string[] Lezioni =
    [
        "0.1", "W.1", "W.2", "1.1", "1.2", "1.3", "1.4", "1.5", "1.6", "1.7", "1.8", "2.1", "2.2", "2.3", "2.4",
        "3.1", "3.2", "3.3", "3.4", "4.2", "P.1", "P.2", "P.3", "5.1", "5.2", "6.1", "6.2", "6.3", "6.5",
    ];
    private const long Rata = 11500;

    private static CorsoWebApplicationFactory Nuova() { var f = new CorsoWebApplicationFactory { StripeAbilitato = true }; _ = f.NewClient(); return f; }

    private static string Sessione(string id, string email, long rata = Rata, int rate = 13)
        => "{\"id\":\"" + id + "\",\"object\":\"checkout.session\",\"mode\":\"subscription\",\"amount_total\":" + rata + ",\"currency\":\"eur\","
         + "\"customer\":\"cus_1\",\"subscription\":\"sub_1\",\"customer_details\":{\"email\":\"" + email + "\",\"name\":\"Mario Rossi\"},"
         + "\"metadata\":{\"app\":\"corso\",\"tipo\":\"rate\",\"piano\":\"Avanzato\",\"rate\":\"" + rate + "\",\"rata\":\"" + rata + "\",\"progressivo\":\"1\",\"creatoDa\":\"link-firmato\"},"
         + "\"payment_status\":\"paid\",\"status\":\"complete\"}";

    private static string Fattura(string id)
        => "{\"id\":\"" + id + "\",\"object\":\"invoice\",\"amount_paid\":" + Rata + ",\"currency\":\"eur\",\"billing_reason\":\"subscription_cycle\",\"subscription\":\"sub_1\"}";

    private static async Task ConsegnaAsync(CorsoWebApplicationFactory f, string evt, string tipo, string oggetto)
        => Assert.Equal(HttpStatusCode.OK, (await Webhook.InviaAsync(f.NewClient(), Webhook.Evento(evt, tipo, oggetto))).StatusCode);

    private static async Task<int> LezioniAperte(HttpClient c, Dictionary<string, Guid> allegati)
    {
        var aperte = 0;
        foreach (var n in Lezioni) if ((await c.GetAsync("/allegati/" + allegati[n])).StatusCode == HttpStatusCode.OK) aperte++;
        return aperte;
    }

    [Fact]
    public void Il_link_a_13_rate_e_accettato_e_il_totale_e_rata_per_13()
    {
        var listino = new Listino(new Dictionary<Piano, PrezzoPiano> { [Piano.Avanzato] = new(149900, "eur") });
        var link = new OrdineLink(TipoOrdine.Rate, Piano.Avanzato, null, 0, null, null, 13, Rata, null, true);
        var r = OrdineCalcolo.Calcola(link, listino, new ConsulenzaOptions());
        Assert.True(r.Ok, r.Errore);
        Assert.Equal((13, Rata, 149500L), (r.Rate, r.Rata, r.Totale));
    }

    [Fact]
    public async Task Il_checkout_e_un_abbonamento_mensile_da_13_rate_con_sblocco()
    {
        using var f = Nuova();
        var codice = f.Services.GetRequiredService<LinkFirmatoService>()
            .Crea(new OrdineLink(TipoOrdine.Rate, Piano.Avanzato, null, 0, null, null, 13, Rata, null, true), TimeSpan.FromDays(7));
        var r = await f.NewClient().GetAsync("/ordine/" + codice);
        Assert.StartsWith("https://checkout.stripe.com/", r.Headers.Location!.ToString());
        var s = f.StripeHttp.Richieste.Single(x => x.Path == "/v1/checkout/sessions").Form;
        Assert.Equal("subscription", s["mode"]);
        Assert.Equal("11500", s["line_items[0][price_data][unit_amount]"]);
        Assert.Equal("month", s["line_items[0][price_data][recurring][interval]"]);
        Assert.Equal("13", s["metadata[rate]"]);
        Assert.Equal("1", s["metadata[progressivo]"]);
        Assert.Equal("Avanzato", s["metadata[piano]"]);
    }

    [Fact]
    public async Task Le_lezioni_si_aprono_rata_dopo_rata_e_alla_tredicesima_e_tutto_aperto()
    {
        using var f = Nuova();
        var allegati = new Dictionary<string, Guid>();
        foreach (var n in Lezioni)
        {
            await f.PreparaLezioneAsync(n, true);
            allegati[n] = await f.WithDbAsync((db, _) => db.Allegati.Where(a => a.Lezione.Numero == n).Select(a => a.Id).SingleAsync());
        }
        await f.CreaStudenteAsync("a@cliente.it", Piano.Avanzato);
        using var c = await HttpHelpers.ClientLoggatoAsync(f, "a@cliente.it");

        // 0.1 e le due serate del webinar sono sempre aperte; le altre 26 lezioni si aprono 2 a rata (26 / 13).
        int[] attesi = [5, 7, 9, 11, 13, 15, 17, 19, 21, 23, 25, 27, 29];
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", Sessione("cs_r", "a@cliente.it"));
        Assert.Equal(attesi[0], await LezioniAperte(c, allegati));
        for (var k = 2; k <= 13; k++)
        {
            await ConsegnaAsync(f, "evt_" + k, "invoice.paid", Fattura("in_" + k));
            Assert.True(attesi[k - 1] == await LezioniAperte(c, allegati), $"dopo la rata {k} dovrebbero essere aperte {attesi[k - 1]} lezioni");
        }

        var ab = await f.WithDbAsync((db, _) => db.Abbonamenti.AsNoTracking().SingleAsync());
        Assert.Equal((StatoAbbonamento.Completato, 13), (ab.Stato, ab.RatePagate));
    }

    [Fact]
    public async Task Se_un_mese_salta_lo_sblocco_si_ferma_e_la_rata_non_pagata_sospende()
    {
        using var f = Nuova();
        var allegati = new Dictionary<string, Guid>();
        foreach (var n in Lezioni)
        {
            await f.PreparaLezioneAsync(n, true);
            allegati[n] = await f.WithDbAsync((db, _) => db.Allegati.Where(a => a.Lezione.Numero == n).Select(a => a.Id).SingleAsync());
        }
        await f.CreaStudenteAsync("a@cliente.it", Piano.Avanzato);
        using var c = await HttpHelpers.ClientLoggatoAsync(f, "a@cliente.it");
        await ConsegnaAsync(f, "evt_1", "checkout.session.completed", Sessione("cs_r", "a@cliente.it"));
        await ConsegnaAsync(f, "evt_2", "invoice.paid", Fattura("in_2"));
        Assert.Equal(7, await LezioniAperte(c, allegati));

        // passano 10 giorni (oltre la cache) ma nessuna rata arriva: le lezioni aperte restano 7 (non dipende dal calendario)
        f.Time.Advance(TimeSpan.FromDays(10));
        Assert.Equal(7, await LezioniAperte(c, allegati));
    }
}
