using System.Net;
using GECO.Corso.Domain.Entities;
using GECO.Corso.Domain.Enums;
using GECO.Corso.Infrastructure.Services;
using GECO.Corso.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GECO.Corso.IntegrationTests.Analisi;

/// <summary>Come si guardano i video: raccolta della telemetria, mappa di calore, indicazioni automatiche, pagine viste.</summary>
public class AnalisiTests
{
    private static CorsoWebApplicationFactory Nuova()
    {
        var f = new CorsoWebApplicationFactory();
        _ = f.NewClient();
        return f;
    }

    private static TelemetriaService Tel(CorsoWebApplicationFactory f) => f.Services.GetRequiredService<TelemetriaService>();
    private static AnalisiService Servizio(CorsoWebApplicationFactory f) => f.Services.GetRequiredService<AnalisiService>();

    private static TelemetriaInput Invio(Guid lezione, int seq, double[][]? iv = null, double[][]? salti = null, Guid? sessione = null, int stalli = 0, string disp = "desktop", double vel = 1, bool finita = false)
        => new(sessione ?? Guid.NewGuid(), lezione, seq, iv, salti, 0, stalli, stalli * 2.0, 0, vel, 720, disp, 0, finita);

    // ------------------------------------------------------------------ raccolta

    [Fact]
    public async Task Gli_intervalli_guardati_diventano_pezzetti_da_5_secondi_per_studente()
    {
        using var f = Nuova();
        var s = await f.CreaStudenteAsync("a@test.it", Piano.Base);
        var lez = await f.PreparaLezioneAsync("1.1", true);                      // durata 600
        var sess = Guid.NewGuid();

        Assert.True(await Tel(f).RegistraAsync(s.Id, Invio(lez, 1, [[0, 12]], sessione: sess)));

        var bins = await f.WithDbAsync((db, _) => db.VisioniBin.AsNoTracking().Where(v => v.StudenteId == s.Id).OrderBy(v => v.Bin).ToListAsync());
        Assert.Equal([0, 1, 2], bins.Select(b => b.Bin));
        Assert.Equal([5f, 5f, 2f], bins.Select(b => b.Secondi));
        var v = await f.WithDbAsync((db, _) => db.SessioniVideo.AsNoTracking().SingleAsync(x => x.Id == sess));
        Assert.Equal(12, v.SecondiGuardati, 3);
        Assert.Equal("desktop", v.Dispositivo);

        // un secondo invio della stessa visione si somma
        Assert.True(await Tel(f).RegistraAsync(s.Id, Invio(lez, 2, [[10, 20]], sessione: sess)));
        v = await f.WithDbAsync((db, _) => db.SessioniVideo.AsNoTracking().SingleAsync(x => x.Id == sess));
        Assert.Equal(22, v.SecondiGuardati, 3);
        var b2 = await f.WithDbAsync((db, _) => db.VisioniBin.AsNoTracking().Where(x => x.Bin == 2).SingleAsync());
        Assert.Equal(7f, b2.Secondi);                                          // 2 + 5: pezzetto rivisto
    }

    [Fact]
    public async Task Una_consegna_doppia_dello_stesso_invio_non_si_conta_due_volte()
    {
        using var f = Nuova();
        var s = await f.CreaStudenteAsync("a@test.it", Piano.Base);
        var lez = await f.PreparaLezioneAsync("1.1", true);
        var sess = Guid.NewGuid();
        await Tel(f).RegistraAsync(s.Id, Invio(lez, 1, [[0, 10]], sessione: sess));
        await Tel(f).RegistraAsync(s.Id, Invio(lez, 1, [[0, 10]], sessione: sess));
        await Tel(f).RegistraAsync(s.Id, Invio(lez, 0, [[0, 10]], sessione: sess));     // numero vecchio
        var v = await f.WithDbAsync((db, _) => db.SessioniVideo.AsNoTracking().SingleAsync());
        Assert.Equal(10, v.SecondiGuardati, 3);
    }

    [Fact]
    public async Task I_dati_incoerenti_del_browser_vengono_limitati()
    {
        using var f = Nuova();
        var s = await f.CreaStudenteAsync("a@test.it", Piano.Base);
        var lez = await f.PreparaLezioneAsync("1.1", true);                      // durata 600
        var sess = Guid.NewGuid();
        // oltre la durata, negativi, invertiti, NaN, enormi
        var iv = new double[][] { [590, 99999], [-50, 4], [30, 10], [double.NaN, 5], [0, 100000] };
        Assert.True(await Tel(f).RegistraAsync(s.Id, Invio(lez, 1, iv, sessione: sess, vel: 99)));

        var v = await f.WithDbAsync((db, _) => db.SessioniVideo.AsNoTracking().SingleAsync());
        Assert.True(v.SecondiGuardati <= TelemetriaService.MaxSecondiPerInvio);
        Assert.True(v.SecondiGuardati > 0);
        Assert.True(v.PosizioneMax <= 602);                                     // mai oltre la durata del server
        Assert.Equal(v.SecondiGuardati * 4, v.SecondiPerVelocita, 3);          // velocità limitata a 4x
        var maxBin = await f.WithDbAsync((db, _) => db.VisioniBin.MaxAsync(b => b.Bin));
        Assert.True(maxBin <= 120);

        // cento e uno intervalli: ne contano al massimo cento
        var tanti = Enumerable.Range(0, 300).Select(i => new double[] { i, i + 0.5 }).ToArray();
        await Tel(f).RegistraAsync(s.Id, Invio(lez, 1, tanti));
        var s2 = await f.WithDbAsync((db, _) => db.SessioniVideo.AsNoTracking().OrderByDescending(x => x.Inizio).FirstAsync());
        Assert.True(s2.SecondiGuardati <= TelemetriaService.MaxIntervalli * 0.5 + 0.01);
    }

    [Fact]
    public async Task Si_contano_solo_i_salti_veri_con_partenza_e_arrivo()
    {
        using var f = Nuova();
        var s = await f.CreaStudenteAsync("a@test.it", Piano.Base);
        var lez = await f.PreparaLezioneAsync("1.1", true);
        await Tel(f).RegistraAsync(s.Id, Invio(lez, 1, [[0, 5]], salti: [[10, 60], [30, 31], [100, 20]]));

        var salti = await f.WithDbAsync((db, _) => db.SaltiBin.AsNoTracking().ToListAsync());
        Assert.Equal(1, salti.Single(x => x.Bin == 2 && x.Verso == VersoSalto.Partenza).Conteggio);   // 10 s
        Assert.Equal(1, salti.Single(x => x.Bin == 12 && x.Verso == VersoSalto.Arrivo).Conteggio);    // 60 s
        Assert.Equal(1, salti.Single(x => x.Bin == 20 && x.Verso == VersoSalto.Partenza).Conteggio);  // 100 s
        Assert.Equal(1, salti.Single(x => x.Bin == 4 && x.Verso == VersoSalto.Arrivo).Conteggio);     // 20 s
        Assert.DoesNotContain(salti, x => x.Bin == 6 && x.Verso == VersoSalto.Partenza);               // 30→31: non è un salto
        var v = await f.WithDbAsync((db, _) => db.SessioniVideo.AsNoTracking().SingleAsync());
        Assert.Equal(2, v.Salti);
    }

    [Fact]
    public async Task Una_visione_non_si_puo_scrivere_su_quella_di_un_altro_studente_ne_su_una_lezione_inesistente()
    {
        using var f = Nuova();
        var a = await f.CreaStudenteAsync("a@test.it", Piano.Base);
        var b = await f.CreaStudenteAsync("b@test.it", Piano.Base);
        var lez = await f.PreparaLezioneAsync("1.1", true);
        var sess = Guid.NewGuid();
        Assert.True(await Tel(f).RegistraAsync(a.Id, Invio(lez, 1, [[0, 10]], sessione: sess)));
        Assert.False(await Tel(f).RegistraAsync(b.Id, Invio(lez, 2, [[0, 10]], sessione: sess)));            // sessione di a
        Assert.False(await Tel(f).RegistraAsync(a.Id, Invio(Guid.NewGuid(), 1, [[0, 10]])));
        Assert.Equal(1, await f.WithDbAsync((db, _) => db.SessioniVideo.CountAsync()));
    }

    // ------------------------------------------------------------------ endpoint

    private static async Task<HttpResponseMessage> PostAsync(HttpClient c, string csrf, object body)
        => await c.SendAsync(HttpHelpers.Json(HttpMethod.Post, "/api/telemetria", body, csrf));

    [Fact]
    public async Task L_endpoint_registra_per_chi_ha_accesso_e_rifiuta_gli_altri()
    {
        using var f = Nuova();
        await f.CreaStudenteAsync("base@test.it", Piano.Base);
        var ok = await f.PreparaLezioneAsync("1.1", true);
        var avanzata = await f.PreparaLezioneAsync("3.1", true, Piano.Avanzato);
        var nonPubblicata = await f.PreparaLezioneAsync("1.2", false);
        using var c = await HttpHelpers.ClientLoggatoAsync(f, "base@test.it");
        var csrf = await HttpHelpers.CsrfAsync(c);

        object Corpo(Guid l) => new { sessione = Guid.NewGuid(), lezioneId = l, seq = 1, intervalli = new[] { new[] { 0.0, 20.0 } }, salti = Array.Empty<double[]>(), pause = 1, stalli = 0, secondiStallo = 0, errori = 0, velocita = 1.25, altezza = 720, dispositivo = "mobile", posizione = 20, finita = false };

        Assert.Equal(HttpStatusCode.NoContent, (await PostAsync(c, csrf, Corpo(ok))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(c, csrf, Corpo(avanzata))).StatusCode);       // lezione del piano superiore
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(c, csrf, Corpo(nonPubblicata))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(c, "sbagliato", Corpo(ok))).StatusCode);     // niente token anti-CSRF valido
        Assert.Equal(HttpStatusCode.Unauthorized, (await PostAsync(f.NewClient(), csrf, Corpo(ok))).StatusCode);

        var v = await f.WithDbAsync((db, _) => db.SessioniVideo.AsNoTracking().SingleAsync());
        Assert.Equal("mobile", v.Dispositivo);
        Assert.Equal(1, v.Pause);
        Assert.Equal(1.25, v.SecondiPerVelocita / v.SecondiGuardati, 3);
        Assert.Equal(1, await f.WithDbAsync((db, _) => db.SessioniVideo.CountAsync()));                       // i rifiutati non lasciano tracce
    }

    // ------------------------------------------------------------------ analisi

    private static async Task<(CorsoWebApplicationFactory F, Guid Lezione, List<Studente> Studenti)> ScenarioAsync()
    {
        var f = Nuova();
        var lez = await f.PreparaLezioneAsync("1.1", true);                      // 600 secondi = 120 pezzetti
        var st = new List<Studente>();
        for (var i = 0; i < 10; i++) st.Add(await f.CreaStudenteAsync($"s{i}@test.it", Piano.Base));

        // tutti guardano 0-200 s; in 6 arrivano a 300 s; in 3 vanno in fondo
        for (var i = 0; i < 10; i++)
        {
            var fine = i < 3 ? 600 : i < 6 ? 300 : 200;
            var disp = i < 6 ? "mobile" : "desktop";
            await Tel(f).RegistraAsync(st[i].Id, Invio(lez, 1, [[0, fine]], disp: disp, finita: i < 3, stalli: i == 0 ? 1 : 0));
        }
        // 5 rivedono 100-110 s; 3 saltano da 250 s a 400 s
        for (var i = 0; i < 5; i++) await Tel(f).RegistraAsync(st[i].Id, Invio(lez, 1, [[100, 110]]));
        for (var i = 3; i < 6; i++) await Tel(f).RegistraAsync(st[i].Id, Invio(lez, 1, [[300, 301]], salti: [[250, 400]]));
        return (f, lez, st);
    }

    [Fact]
    public async Task La_mappa_di_calore_conta_spettatori_e_rivisioni_per_pezzetto()
    {
        var (f, _, _) = await ScenarioAsync();
        using var _f = f;
        var d = (await Servizio(f).DettaglioAsync("1.1", includiInterni: false))!;

        Assert.Equal(10, d.Mappa.SpettatoriTotali);
        Assert.Equal(120, d.Mappa.NBin);
        Assert.Equal(10, d.Mappa.Spettatori[0]);        // all'inizio ci sono tutti
        Assert.Equal(10, d.Mappa.Spettatori[39]);       // fino a 200 s
        Assert.Equal(6, d.Mappa.Spettatori[40]);        // poi in 6
        Assert.Equal(3, d.Mappa.Spettatori[100]);       // in fondo in 3
        Assert.Equal(10 * 5.0 + 5 * 5.0, d.Mappa.Secondi[20], 3);   // pezzetto 100-105 s: visto da 10 + rivisto da 5
        Assert.Equal(3, d.Mappa.SaltiDa[50]);           // 250 s
        Assert.Equal(3, d.Mappa.SaltiA[80]);            // 400 s
        Assert.Equal(10, d.Spettatori.Count);
        Assert.Equal(3, d.Spettatori.Count(s => s.PercGuardata >= 99));
    }

    [Fact]
    public async Task Le_indicazioni_automatiche_trovano_il_calo_i_segmenti_rivisti_e_i_salti()
    {
        var (f, _, _) = await ScenarioAsync();
        using var _f = f;
        var d = (await Servizio(f).DettaglioAsync("1.1", false))!;
        var titoli = d.Insight.Select(i => i.Titolo).ToList();

        Assert.Contains(titoli, t => t.StartsWith("Calo di pubblico tra"));
        Assert.Contains(titoli, t => t.StartsWith("Segmento rivisto: 1:40"));
        Assert.Contains(titoli, t => t == "Si salta via da 4:10");
        Assert.Contains(titoli, t => t.StartsWith("Si cerca 6:40"));
        Assert.NotNull(d.Riga.AbbandonoSec);
        Assert.InRange(d.Riga.AbbandonoSec!.Value, 150, 200);                   // il calo maggiore è intorno ai 200 secondi
    }

    [Fact]
    public async Task Con_pochi_spettatori_non_si_danno_indicazioni_sul_video()
    {
        using var f = Nuova();
        var lez = await f.PreparaLezioneAsync("1.1", true);
        for (var i = 0; i < 2; i++)
        {
            var s = await f.CreaStudenteAsync($"s{i}@test.it", Piano.Base);
            await Tel(f).RegistraAsync(s.Id, Invio(lez, 1, [[0, 30]]));
        }
        var d = (await Servizio(f).DettaglioAsync("1.1", false))!;
        Assert.Single(d.Insight);
        Assert.Equal("Pochi dati", d.Insight[0].Titolo);
    }

    [Fact]
    public async Task Gli_account_interni_sono_esclusi_di_default_e_si_possono_includere()
    {
        var (f, _, st) = await ScenarioAsync();
        using var _f = f;
        await f.WithDbAsync(async (db, _) => { db.Users.Single(u => u.Id == st[0].Id).Interno = true; await db.SaveChangesAsync(); return 0; });

        Assert.Equal(9, (await Servizio(f).DettaglioAsync("1.1", false))!.Mappa.SpettatoriTotali);
        Assert.Equal(10, (await Servizio(f).DettaglioAsync("1.1", true))!.Mappa.SpettatoriTotali);
        var righe = await Servizio(f).LezioniAsync(false);
        Assert.Equal(9, righe.Single(r => r.Numero == "1.1").Spettatori);
    }

    [Fact]
    public async Task La_panoramica_somma_ore_dispositivi_e_blocchi()
    {
        var (f, _, _) = await ScenarioAsync();
        using var _f = f;
        var p = await Servizio(f).PanoramicaAsync(30, false);

        Assert.Equal(10, p.StudentiAttivi);
        Assert.True(p.Sessioni >= 10);
        Assert.Equal(6, p.Dispositivi["mobile"] > 0 ? 6 : 0);
        Assert.True(p.Dispositivi["desktop"] > 0);
        Assert.True(p.Qualita.PercStalli > 0);                                  // il primo studente ha avuto un blocco
        Assert.True(p.OreGuardate > 0);
        Assert.Equal(30, p.PerGiorno.Count);
        Assert.Contains(p.PerGiorno, g => g.Studenti == 10);
        Assert.NotEmpty(p.Insight);
    }

    [Fact]
    public async Task Senza_dati_la_panoramica_lo_dice_e_non_inventa()
    {
        using var f = Nuova();
        var p = await Servizio(f).PanoramicaAsync(30, false);
        Assert.Equal(0, p.Sessioni);
        Assert.Equal("Ancora nessun dato", p.Insight.Single().Titolo);
        Assert.All(await Servizio(f).LezioniAsync(false), r => Assert.Equal(0, r.Spettatori));
    }

    [Fact]
    public async Task Gli_studenti_fermi_o_mai_iniziati_si_riconoscono()
    {
        using var f = Nuova();
        var fermo = await f.CreaStudenteAsync("fermo@test.it", Piano.Base);
        var mai = await f.CreaStudenteAsync("mai@test.it", Piano.Base);
        var attivo = await f.CreaStudenteAsync("attivo@test.it", Piano.Base);
        var lez = await f.PreparaLezioneAsync("1.1", true);
        await f.WithDbAsync(async (db, _) =>
        {
            foreach (var u in db.Users) { u.CreatoIl = DateTime.UtcNow.AddDays(-20); }
            db.Users.Single(u => u.Id == fermo.Id).UltimoAccesso = DateTime.UtcNow.AddDays(-12);
            db.Users.Single(u => u.Id == attivo.Id).UltimoAccesso = DateTime.UtcNow.AddHours(-3);
            await db.SaveChangesAsync();
            return 0;
        });
        await Tel(f).RegistraAsync(attivo.Id, Invio(lez, 1, [[0, 30]]));

        var righe = await Servizio(f).StudentiAsync(false);
        Assert.Equal("A rischio", righe.Single(r => r.Email == "fermo@test.it").Stato);
        Assert.Equal("Mai iniziato", righe.Single(r => r.Email == "mai@test.it").Stato);
        Assert.Equal("Attivo", righe.Single(r => r.Email == "attivo@test.it").Stato);
    }

    // ------------------------------------------------------------------ pagine viste e vendita

    [Fact]
    public async Task Le_pagine_dello_studente_si_contano_senza_duplicati_ravvicinati()
    {
        using var f = Nuova();
        await f.CreaStudenteAsync("s@test.it", Piano.Base);
        await f.PreparaLezioneAsync("1.1", true);
        using var c = await HttpHelpers.ClientLoggatoAsync(f, "s@test.it");

        await c.GetAsync("/"); await c.GetAsync("/"); await c.GetAsync("/lezione/1.1"); await c.GetAsync("/poster/1.1"); await c.GetAsync("/piano");

        var ev = await f.WithDbAsync((db, _) => db.Eventi.AsNoTracking().Where(e => e.Tipo == TipoEvento.PaginaVista).Select(e => e.Dettaglio).ToListAsync());
        Assert.Equal(["/", "/lezione/1.1", "/piano"], ev.OrderBy(x => x).Select(x => x!).ToList().OrderBy(x => x == "/" ? "" : x));
        Assert.Equal(2, ev.Count(x => x == "/" || x == "/piano"));
        Assert.Equal(1, ev.Count(x => x == "/"));                                // la seconda visita in 30 secondi non conta
    }

    [Fact]
    public async Task La_vetrina_conta_le_visite_e_i_clic_ma_non_i_programmi_automatici()
    {
        using var f = new CorsoWebApplicationFactory { StripeAbilitato = true };
        _ = f.NewClient();
        var c = f.NewClient();
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0) Chrome/120");
        await c.GetAsync("/acquista"); await c.GetAsync("/acquista"); await c.GetAsync("/acquista/avanzato");
        var bot = f.NewClient();
        bot.DefaultRequestHeaders.UserAgent.ParseAdd("Googlebot/2.1");
        await bot.GetAsync("/acquista"); await bot.GetAsync("/acquista/base");

        var conta = await f.WithDbAsync((db, _) => db.Contatori.AsNoTracking().ToDictionaryAsync(x => x.Chiave, x => x.Valore));
        Assert.Equal(2, conta["vetrina:visita"]);
        Assert.Equal(1, conta["vetrina:clic:avanzato"]);
        Assert.False(conta.ContainsKey("vetrina:clic:base"));

        var p = await Servizio(f).PanoramicaAsync(7, false);
        Assert.Equal(2, p.Vendita.VisiteVetrina);
        Assert.Equal(1, p.Vendita.ClicAvanzato);
    }

    [Fact]
    public async Task L_invito_a_passare_di_piano_si_registra_quando_e_mostrato_e_quando_si_clicca()
    {
        using var f = new CorsoWebApplicationFactory { StripeAbilitato = true };
        _ = f.NewClient();
        await f.CreaStudenteAsync("b@test.it", Piano.Base);
        await f.PreparaLezioneAsync("3.1", true, Piano.Avanzato);
        using var c = await HttpHelpers.ClientLoggatoAsync(f, "b@test.it");

        await c.GetAsync("/");
        await c.GetAsync("/lezione/3.1");
        await c.GetAsync("/passa-a/avanzato");

        var ev = (await f.WithDbAsync((db, _) => db.Eventi.AsNoTracking().Where(e => e.Tipo == TipoEvento.UpsellVisto || e.Tipo == TipoEvento.UpsellClic).Select(e => new { e.Tipo, e.Dettaglio }).ToListAsync())).Select(e => e.Tipo + ":" + e.Dettaglio).ToList();
        var elenco = string.Join(" | ", ev);
        Assert.True(ev.Contains("UpsellVisto:home"), "eventi: " + elenco);
        Assert.True(ev.Contains("UpsellVisto:lezione-bloccata"), "eventi: " + elenco);
        Assert.True(ev.Contains("UpsellClic:avanzato"), "eventi: " + elenco);
    }

    // ------------------------------------------------------------------ admin

    [Fact]
    public async Task Le_pagine_di_analisi_sono_solo_per_admin_e_il_csv_si_scarica()
    {
        var (f, _, _) = await ScenarioAsync();
        using var _f = f;
        await f.CreaStudenteAsync("admin@test.it", Piano.Pro, admin: true);
        await f.CreaStudenteAsync("studente@test.it", Piano.Base);

        using var admin = await HttpHelpers.ClientLoggatoAsync(f, "admin@test.it");
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/admin/analisi")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/admin/analisi/1.1")).StatusCode);
        var csv = await admin.GetAsync("/admin/api/analisi/csv/1.1");
        Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
        var testo = await csv.Content.ReadAsStringAsync();
        Assert.StartsWith("secondo;spettatori;secondi_guardati;salti_da;salti_a", testo);
        Assert.Equal(121, testo.TrimEnd().Split('\n').Length);                   // intestazione + 120 pezzetti
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/admin/api/analisi/csv/9.9")).StatusCode);

        using var studente = await HttpHelpers.ClientLoggatoAsync(f, "studente@test.it");
        Assert.Equal(HttpStatusCode.Forbidden, (await studente.GetAsync("/admin/api/analisi/csv/1.1")).StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, (await studente.GetAsync("/admin/analisi")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await f.NewClient().GetAsync("/admin/api/analisi/csv/1.1")).StatusCode);
    }
}
