using System.Net;
using System.Security.Claims;
using GECO.Corso.Domain.Entities;
using GECO.Corso.Domain.Enums;
using GECO.Corso.Infrastructure.Seeding;
using GECO.Corso.IntegrationTests.Infrastructure;
using GECO.Corso.Web.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GECO.Corso.IntegrationTests;

public class TestEAttestatoTests
{
    private static CorsoWebApplicationFactory Nuova() { var f = new CorsoWebApplicationFactory(); _ = f.NewClient(); return f; }

    private static Task AggiungiDomandaAsync(CorsoWebApplicationFactory f, Guid lezione) => f.WithDbAsync(async (db, _) =>
    {
        db.Domande.Add(new DomandaTest { LezioneId = lezione, Ordine = 1, Testo = "Quanto fa due piu due?", Opzioni = ["tre", "quattro", "cinque"], Corretta = 1, Spiegazione = "SPIEGAZIONE-SEGRETA" });
        await db.SaveChangesAsync();
    });

    private static Task CompletaAsync(CorsoWebApplicationFactory f, Guid studente, Guid lezione) => f.WithDbAsync(async (db, _) =>
    {
        var a = Avanzamento.Create(studente, lezione, DateTime.UtcNow);
        a.CompletataIl = DateTime.UtcNow;
        db.Avanzamenti.Add(a);
        await db.SaveChangesAsync();
    });

    private static ClaimsPrincipal Utente(Guid id) => new(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, id.ToString())], "test"));

    private static async Task<T> ConServizioAsync<TS, T>(CorsoWebApplicationFactory f, Func<TS, Task<T>> azione) where TS : notnull
    {
        await using var scope = f.Services.CreateAsyncScope();
        return await azione(scope.ServiceProvider.GetRequiredService<TS>());
    }

    [Fact]
    public async Task Il_test_si_apre_a_lezione_completata_e_non_mostra_le_risposte_prima_della_consegna()
    {
        using var f = Nuova();
        var l = await f.PreparaLezioneAsync("1.1", pubblicata: true, Piano.Base);
        await AggiungiDomandaAsync(f, l);
        var s = await f.CreaStudenteAsync("t@test.it", Piano.Base);
        var c = await HttpHelpers.ClientLoggatoAsync(f, "t@test.it");

        var prima = await c.GetStringAsync("/lezione/1.1/test");
        Assert.Contains("data-test-chiuso", prima);
        Assert.DoesNotContain("data-form-test", prima);

        await CompletaAsync(f, s.Id, l);
        var aperto = await c.GetStringAsync("/lezione/1.1/test");
        Assert.Contains("data-form-test", aperto);
        Assert.DoesNotContain("SPIEGAZIONE-SEGRETA", aperto);
        Assert.DoesNotContain("risposta giusta)", aperto);
    }

    [Fact]
    public async Task Si_corregge_sul_server_si_puo_rifare_e_lo_storico_resta_solo_proprio()
    {
        using var f = Nuova();
        var l = await f.PreparaLezioneAsync("1.1", pubblicata: true, Piano.Base);
        await AggiungiDomandaAsync(f, l);
        var s = await f.CreaStudenteAsync("t@test.it", Piano.Base);
        var altro = await f.CreaStudenteAsync("altro@test.it", Piano.Base);
        await CompletaAsync(f, s.Id, l);
        await CompletaAsync(f, altro.Id, l);
        var domanda = await f.WithDbAsync((db, _) => db.Domande.Select(d => d.Id).FirstAsync());

        var sbagliata = await ConServizioAsync<TestService, ProvaTest?>(f, t => t.ConsegnaAsync(Utente(s.Id), l, new Dictionary<Guid, int> { [domanda] = 0 }));
        var giusta = await ConServizioAsync<TestService, ProvaTest?>(f, t => t.ConsegnaAsync(Utente(s.Id), l, new Dictionary<Guid, int> { [domanda] = 1 }));
        Assert.Equal((0, 1), (sbagliata!.Giuste, sbagliata.Totale));
        Assert.Equal((1, 1), (giusta!.Giuste, giusta.Totale));

        // cambiare le domande non tocca le prove già fatte
        var admin = f.Services.GetRequiredService<AdminService>();
        Assert.Null(await admin.SalvaTestAsync(l, "? Nuova\n+ si\n- no", "Fare cose nuove"));
        var storico = await ConServizioAsync<TestService, List<ProvaTest>>(f, t => t.StoricoAsync(s.Id, l));
        Assert.Equal(2, storico.Count);
        Assert.All(storico, p => Assert.Equal("Quanto fa due piu due?", p.Risposte.Single().Domanda));
        Assert.Equal(2, (await admin.ProveAsync()).Count);

        var c = await HttpHelpers.ClientLoggatoAsync(f, "altro@test.it");
        var pagina = await c.GetStringAsync($"/lezione/1.1/test?prova={giusta.Id}");
        Assert.DoesNotContain("data-esito", pagina);
        Assert.DoesNotContain("Quanto fa due piu due?", pagina);
    }

    [Fact]
    public async Task Il_form_di_consegna_funziona_dal_browser()
    {
        using var f = Nuova();
        var l = await f.PreparaLezioneAsync("1.1", pubblicata: true, Piano.Base);
        await AggiungiDomandaAsync(f, l);
        var s = await f.CreaStudenteAsync("t@test.it", Piano.Base);
        await CompletaAsync(f, s.Id, l);
        var domanda = await f.WithDbAsync((db, _) => db.Domande.Select(d => d.Id).FirstAsync());
        var c = await HttpHelpers.ClientLoggatoAsync(f, "t@test.it");

        var r = await HttpHelpers.PostFormAsync(c, $"/test/{l}", new Dictionary<string, string> { [$"d_{domanda}"] = "1" }, "/lezione/1.1/test");
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        var esito = await c.GetStringAsync(r.Headers.Location);
        Assert.Contains("data-correzione=\"giusta\"", esito);
        Assert.Contains("SPIEGAZIONE-SEGRETA", esito);
    }

    [Fact]
    public async Task Niente_test_su_lezioni_non_accessibili()
    {
        using var f = Nuova();
        var avanzata = await f.PreparaLezioneAsync("3.1", pubblicata: true, Piano.Avanzato);
        await AggiungiDomandaAsync(f, avanzata);
        var s = await f.CreaStudenteAsync("t@test.it", Piano.Base);
        await CompletaAsync(f, s.Id, avanzata);   // avanzamento rimasto da un piano precedente

        Assert.Null(await ConServizioAsync<TestService, ProvaTest?>(f, t => t.ConsegnaAsync(Utente(s.Id), avanzata, new Dictionary<Guid, int>())));
        var c = await HttpHelpers.ClientLoggatoAsync(f, "t@test.it");
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync("/lezione/3.1/test")).StatusCode);
    }

    [Fact]
    public async Task Attestato_quando_il_percorso_e_completo_e_resta_valido_se_il_corso_cresce()
    {
        using var f = Nuova();
        var uno = await f.PreparaLezioneAsync("1.1", pubblicata: true, Piano.Base);
        var due = await f.PreparaLezioneAsync("1.2", pubblicata: true, Piano.Base);
        var inArrivo = await f.PreparaLezioneAsync("1.3", pubblicata: true, Piano.Base, conVideo: false);
        await f.WithDbAsync(async (db, _) => { await db.Allegati.Where(x => x.LezioneId == inArrivo).ExecuteDeleteAsync(); });   // senza video né allegati: non blocca
        await f.PreparaLezioneAsync("3.1", pubblicata: true, Piano.Avanzato);                // di un altro piano
        await f.WithDbAsync(async (db, _) => { (await db.Lezioni.FirstAsync(x => x.Id == uno)).Competenze = "Scegliere un modello"; await db.SaveChangesAsync(); });
        var s = await f.CreaStudenteAsync("t@test.it", Piano.Base);
        await CompletaAsync(f, s.Id, uno);

        var (no, errore) = await ConServizioAsync<AttestatoService, (Attestato?, string?)>(f, a => a.EmettiAsync(s.Id, "Mario Rossi"));
        Assert.Null(no);
        Assert.NotNull(errore);

        await CompletaAsync(f, s.Id, due);
        var c = await HttpHelpers.ClientLoggatoAsync(f, "t@test.it");
        var invio = await HttpHelpers.PostFormAsync(c, "/attestato/emetti", new Dictionary<string, string> { ["nome"] = "  Mario   Rossi " }, "/attestato");
        Assert.Equal("/attestato", invio.Headers.Location?.OriginalString);
        Assert.Contains("data-attestato", await c.GetStringAsync("/attestato"));
        var att = await f.WithDbAsync((db, _) => db.Attestati.AsNoTracking().SingleAsync());
        Assert.Equal(("Mario Rossi", Piano.Base), (att.Nome, att.Piano));
        Assert.Equal("Scegliere un modello", Assert.Single(Assert.Single(att.Competenze).Voci));

        await f.PreparaLezioneAsync("1.4", pubblicata: true, Piano.Base);   // lezione nuova dopo l'emissione
        var pdf = await c.GetAsync($"/attestato/{att.Codice}.pdf");
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString((await pdf.Content.ReadAsByteArrayAsync())[..4]));

        await f.CreaStudenteAsync("altro@test.it", Piano.Pro);
        var d = await HttpHelpers.ClientLoggatoAsync(f, "altro@test.it");
        Assert.Equal(HttpStatusCode.NotFound, (await d.GetAsync($"/attestato/{att.Codice}.pdf")).StatusCode);
        var verifica = await f.NewClient().GetAsync($"/verifica/{att.Codice}");   // pubblica
        Assert.Equal(HttpStatusCode.OK, verifica.StatusCode);
        Assert.Contains("Mario Rossi", await verifica.Content.ReadAsStringAsync());
        var sbagliato = await f.NewClient().GetAsync("/verifica/XXXX-XXXX-XXXX");
        Assert.Equal(HttpStatusCode.OK, sbagliato.StatusCode);
        Assert.Contains("Attestato non trovato", await sbagliato.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData(Piano.Starter, false)]
    [InlineData(Piano.Base, true)]
    public async Task Starter_non_ha_attestato(Piano piano, bool previsto)
    {
        using var f = Nuova();
        var l = await f.PreparaLezioneAsync("1.1", pubblicata: true, Piano.Starter);
        var s = await f.CreaStudenteAsync("t@test.it", piano);
        await CompletaAsync(f, s.Id, l);
        var sit = await ConServizioAsync<AttestatoService, SituazioneAttestato?>(f, a => a.SituazioneAsync(s.Id));
        Assert.Equal((previsto, previsto), (sit!.Previsto, sit.PuoEmettere));
    }

    [Fact]
    public async Task Moduli_scelti_non_hanno_attestato()
    {
        using var f = Nuova();
        var l = await f.PreparaLezioneAsync("1.1", pubblicata: true, Piano.Base);
        var s = await f.CreaStudenteAsync("t@test.it", Piano.Base);
        var modulo = await f.WithDbAsync((db, _) => db.Lezioni.Where(x => x.Id == l).Select(x => x.ModuloId).FirstAsync());
        Assert.Null(await f.Services.GetRequiredService<AdminService>().ImpostaModuliAsync(s.Id, [modulo]));
        await CompletaAsync(f, s.Id, l);
        var sit = await ConServizioAsync<AttestatoService, SituazioneAttestato?>(f, a => a.SituazioneAsync(s.Id));
        Assert.False(sit!.PuoEmettere);
    }

    [Fact]
    public async Task Le_domande_incluse_si_importano_una_volta_e_sono_ben_formate()
    {
        var sorgente = ImportaTest.Sorgente();
        Assert.Equal(31, sorgente.Count);
        var posizioni = sorgente.Values.SelectMany(l => l.Domande.Select((d, i) => ImportaTest.Disponi(d, i).Corretta)).GroupBy(x => x).ToList();
        Assert.Equal(4, posizioni.Count);                                   // la risposta giusta cade in tutte le posizioni
        Assert.All(posizioni, g => Assert.InRange(g.Count(), 15, 70));
        Assert.All(sorgente, kv =>
        {
            Assert.NotEmpty(kv.Value.Competenze);
            Assert.True(kv.Value.Domande.Count >= 4, kv.Key);
            Assert.All(kv.Value.Domande, d =>
            {
                Assert.Equal(3, d.Sbagliate.Count);
                Assert.Equal(4, d.Sbagliate.Append(d.Giusta).Select(x => x.Trim().ToLowerInvariant()).Distinct().Count());
                Assert.False(string.IsNullOrWhiteSpace(d.Spiegazione));
            });
        });

        // quello che l'admin vede nell'editor si deve poter risalvare identico, per ogni lezione
        foreach (var (cartella, t) in sorgente)
        {
            var domande = t.Domande.Select((d, i) => { var (o, c) = ImportaTest.Disponi(d, i); return new DomandaTest { Ordine = i + 1, Testo = d.Testo, Opzioni = o, Corretta = c, Spiegazione = d.Spiegazione }; }).ToList();
            var (rilette, errore) = GECO.Corso.Domain.TestoDomande.Leggi(GECO.Corso.Domain.TestoDomande.Scrivi(domande), Guid.NewGuid());
            Assert.True(errore is null, $"{cartella}: {errore}");
            Assert.Equal(domande.Select(d => (d.Testo, string.Join('|', d.Opzioni), d.Corretta, d.Spiegazione)), rilette.Select(d => (d.Testo, string.Join('|', d.Opzioni), d.Corretta, d.Spiegazione)));
        }

        using var f = Nuova();
        var primo = await f.WithDbAsync((db, _) => ImportaTest.EseguiAsync(db));
        var secondo = await f.WithDbAsync((db, _) => ImportaTest.EseguiAsync(db));
        Assert.Equal(0, secondo.Domande);
        Assert.Equal(primo.Domande, await f.WithDbAsync((db, _) => db.Domande.CountAsync()));

        var lezione = await f.WithDbAsync((db, _) => db.Lezioni.Where(l => l.Numero == "1.1").Select(l => l.Id).FirstAsync());
        Assert.Null(await f.Services.GetRequiredService<AdminService>().SalvaTestAsync(lezione, "", ""));
        Assert.Equal(0, (await f.WithDbAsync((db, _) => ImportaTest.EseguiAsync(db))).Domande);   // un test tolto non ritorna
    }
}
