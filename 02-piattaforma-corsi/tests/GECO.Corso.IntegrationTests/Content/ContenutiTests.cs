using System.Net;
using System.Text;
using GECO.Corso.Domain.Entities;
using GECO.Corso.Domain.Enums;
using GECO.Corso.Infrastructure.Content;
using GECO.Corso.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GECO.Corso.IntegrationTests.Content;

public class ContenutiTests
{
    private static CorsoWebApplicationFactory Nuova()
    {
        var f = new CorsoWebApplicationFactory();
        _ = f.NewClient(); // avvia l'host: migration e catalogo
        return f;
    }

    private static ContenutiService Svc(CorsoWebApplicationFactory f) => f.Services.GetRequiredService<ContenutiService>();
    private static ConversioneService Conv(CorsoWebApplicationFactory f) => f.Services.GetRequiredService<ConversioneService>();

    private static async Task<Guid> ModuloAsync(CorsoWebApplicationFactory f, string codice)
        => await f.WithDbAsync((db, _) => db.Moduli.Where(m => m.Codice == codice).Select(m => m.Id).SingleAsync());

    private static async Task<Guid> LezioneAsync(CorsoWebApplicationFactory f, string numero)
        => await f.WithDbAsync((db, _) => db.Lezioni.Where(l => l.Numero == numero).Select(l => l.Id).SingleAsync());

    private static Stream Testo(string t) => new MemoryStream(Encoding.UTF8.GetBytes(t));

    // ------------------------------------------------------------------ moduli

    [Fact]
    public async Task Crea_modulo_in_coda_e_rifiuta_codici_doppi_o_non_validi()
    {
        using var f = Nuova();
        Assert.True((await Svc(f).CreaModuloAsync("7", "Casi d'uso")).Ok);
        var m = await f.WithDbAsync((db, _) => db.Moduli.AsNoTracking().OrderBy(x => x.Ordine).LastAsync());
        Assert.Equal("7", m.Codice);
        Assert.Equal(11, m.Ordine); // 10 moduli del catalogo + 1

        Assert.False((await Svc(f).CreaModuloAsync("7", "Doppio")).Ok);
        Assert.False((await Svc(f).CreaModuloAsync("", "Senza codice")).Ok);
        Assert.False((await Svc(f).CreaModuloAsync("1234567", "Codice lungo")).Ok);
        Assert.False((await Svc(f).CreaModuloAsync("a/b", "Strano")).Ok);
        Assert.False((await Svc(f).CreaModuloAsync("8", "  ")).Ok);
    }

    [Fact]
    public async Task Cambiare_il_codice_del_modulo_rinumera_le_lezioni_ma_non_i_file()
    {
        using var f = Nuova();
        await f.PreparaLezioneAsync("2.3", true);
        var id = await ModuloAsync(f, "2");

        var e = await Svc(f).ModificaModuloAsync(id, "9", "Agenti 2.0");
        Assert.True(e.Ok, e.Errore);

        var lezioni = await f.WithDbAsync((db, _) => db.Lezioni.AsNoTracking().Where(l => l.ModuloId == id).OrderBy(l => l.Ordine).ToListAsync());
        Assert.Equal(["9.1", "9.2", "9.3", "9.4"], lezioni.Select(l => l.Numero));
        Assert.Equal("2.3", lezioni.Single(l => l.Numero == "9.3").Cartella);        // i file restano dove sono
        Assert.True(File.Exists(Path.Combine(f.VideoRoot, "2.3", "master.m3u8")));
        Assert.Equal("Agenti 2.0", (await f.WithDbAsync((db, _) => db.Moduli.AsNoTracking().SingleAsync(m => m.Id == id))).Titolo);
    }

    [Fact]
    public async Task Cambio_codice_verso_uno_gia_usato_e_rifiutato()
    {
        using var f = Nuova();
        var e = await Svc(f).ModificaModuloAsync(await ModuloAsync(f, "2"), "3", "Agenti");
        Assert.False(e.Ok);
        Assert.Equal("2.1", (await f.WithDbAsync((db, _) => db.Lezioni.AsNoTracking().OrderBy(l => l.Ordine).FirstAsync(l => l.Numero.StartsWith("2.")))).Numero);
    }

    [Fact]
    public async Task Si_puo_spostare_un_modulo_su_e_giu_e_gli_estremi_non_fanno_nulla()
    {
        using var f = Nuova();
        var ordine = async () => (await Svc(f).ElencoAsync()).Select(m => m.Codice).ToList();
        Assert.Equal(["0", "W", "1", "2", "3", "4", "P", "5", "V", "6"], await ordine());

        await Svc(f).SpostaModuloAsync(await ModuloAsync(f, "2"), -1);
        Assert.Equal(["0", "W", "2", "1", "3", "4", "P", "5", "V", "6"], await ordine());
        await Svc(f).SpostaModuloAsync(await ModuloAsync(f, "2"), -1);
        await Svc(f).SpostaModuloAsync(await ModuloAsync(f, "2"), -1); // già in cima
        Assert.Equal(["2", "0", "W", "1", "3", "4", "P", "5", "V", "6"], await ordine());
        await Svc(f).SpostaModuloAsync(await ModuloAsync(f, "6"), 1);   // già in fondo
        Assert.Equal("6", (await ordine()).Last());
        Assert.Equal(Enumerable.Range(1, 10), (await f.WithDbAsync((db, _) => db.Moduli.AsNoTracking().OrderBy(m => m.Ordine).Select(m => m.Ordine).ToListAsync())));
    }

    [Fact]
    public async Task Elimina_modulo_vuoto_ok_con_lezioni_solo_se_confermato_e_toglie_anche_i_file()
    {
        using var f = Nuova();
        Assert.True((await Svc(f).CreaModuloAsync("7", "Vuoto")).Ok);
        Assert.True((await Svc(f).EliminaModuloAsync(await ModuloAsync(f, "7"), conLezioni: false)).Ok);
        Assert.False(await f.WithDbAsync((db, _) => db.Moduli.AnyAsync(m => m.Codice == "7")));

        await f.PreparaLezioneAsync("2.3", true);
        var id = await ModuloAsync(f, "2");
        Assert.False((await Svc(f).EliminaModuloAsync(id, conLezioni: false)).Ok);          // senza conferma: no
        Assert.True(await f.WithDbAsync((db, _) => db.Moduli.AnyAsync(m => m.Id == id)));

        Assert.True((await Svc(f).EliminaModuloAsync(id, conLezioni: true)).Ok);
        Assert.False(await f.WithDbAsync((db, _) => db.Moduli.AnyAsync(m => m.Id == id)));
        Assert.Equal(0, await f.WithDbAsync((db, _) => db.Lezioni.CountAsync(l => l.Numero.StartsWith("2."))));
        Assert.False(Directory.Exists(Path.Combine(f.VideoRoot, "2.3")));
    }

    // ------------------------------------------------------------------ lezioni

    [Fact]
    public async Task Nuova_lezione_prende_il_prossimo_numero_libero_ha_cartella_propria_e_non_e_pubblicata()
    {
        using var f = Nuova();
        var m = await ModuloAsync(f, "2");
        Assert.True((await Svc(f).CreaLezioneAsync(m, "  Agenti nel CRM ", Piano.Avanzato)).Ok);
        Assert.True((await Svc(f).CreaLezioneAsync(m, "Seconda", Piano.Base)).Ok);

        var nuove = await f.WithDbAsync((db, _) => db.Lezioni.AsNoTracking().Where(l => l.ModuloId == m && l.Cartella != l.Numero).OrderBy(l => l.Ordine).ToListAsync());
        Assert.Equal(["2.5", "2.6"], nuove.Select(l => l.Numero));
        Assert.Equal("Agenti nel CRM", nuove[0].Titolo);
        Assert.Equal(Piano.Avanzato, nuove[0].PianoMinimo);
        Assert.All(nuove, l => { Assert.False(l.Pubblicata); Assert.StartsWith("l", l.Cartella); Assert.True(PercorsiLezione.CartellaOk(l.Cartella)); });
        Assert.NotEqual(nuove[0].Cartella, nuove[1].Cartella);
        Assert.False((await Svc(f).CreaLezioneAsync(m, " ", Piano.Base)).Ok);
    }

    [Theory]
    [InlineData("2.9", true)]
    [InlineData("2.1", false)]    // già usato
    [InlineData("3.9", false)]    // prefisso di un altro modulo
    [InlineData("2", false)]
    [InlineData("2.x", false)]
    [InlineData("2.9999", false)]
    [InlineData("../2.9", false)]
    public async Task Il_numero_della_lezione_si_puo_cambiare_solo_se_valido_unico_e_del_suo_modulo(string numero, bool atteso)
    {
        using var f = Nuova();
        var id = await LezioneAsync(f, "2.2");
        var e = await Svc(f).ModificaLezioneAsync(id, numero, "Memoria", "descrizione", Piano.Pro, false);
        Assert.Equal(atteso, e.Ok);
        var l = await f.WithDbAsync((db, _) => db.Lezioni.AsNoTracking().SingleAsync(x => x.Id == id));
        Assert.Equal(atteso ? numero : "2.2", l.Numero);
        Assert.Equal(atteso ? "Memoria" : "Tool calling", l.Titolo);
        Assert.Equal("2.2", l.Cartella); // la cartella dei file non cambia mai
    }

    [Fact]
    public async Task Modifica_lezione_salva_titolo_descrizione_piano_e_pubblicazione_e_rifiuta_titolo_vuoto()
    {
        using var f = Nuova();
        var id = await LezioneAsync(f, "1.2");
        Assert.True((await Svc(f).ModificaLezioneAsync(id, "1.2", "Prompt avanzati", " desc ", Piano.Avanzato, true)).Ok);
        var l = await f.WithDbAsync((db, _) => db.Lezioni.AsNoTracking().SingleAsync(x => x.Id == id));
        Assert.Equal(("Prompt avanzati", "desc", Piano.Avanzato, true), (l.Titolo, l.Descrizione, l.PianoMinimo, l.Pubblicata));
        Assert.False((await Svc(f).ModificaLezioneAsync(id, "1.2", "  ", null, Piano.Base, false)).Ok);
    }

    [Fact]
    public async Task Una_lezione_vuota_si_puo_pubblicare_chi_ha_il_piano_la_vede_in_arrivo_gli_altri_bloccata()
    {
        using var f = Nuova();
        await f.CreaStudenteAsync("base@test.it", Piano.Base);
        await f.CreaStudenteAsync("avanzato@test.it", Piano.Avanzato);
        var id = await LezioneAsync(f, "3.1");                                  // Avanzato, nessun video né allegati
        Assert.True((await Svc(f).ImpostaPubblicataAsync(id, true)).Ok);

        using var avanzato = await HttpHelpers.ClientLoggatoAsync(f, "avanzato@test.it");
        var modulo = await (await avanzato.GetAsync("/modulo/3")).Content.ReadAsStringAsync();
        Assert.Contains("In arrivo", modulo);
        var pagina = await (await avanzato.GetAsync("/lezione/3.1")).Content.ReadAsStringAsync();
        Assert.Contains("data-in-arrivo", pagina);
        Assert.DoesNotContain("data-player", pagina);
        Assert.DoesNotContain("Segna come completata", pagina);

        using var basic = await HttpHelpers.ClientLoggatoAsync(f, "base@test.it");
        var moduloBase = await (await basic.GetAsync("/modulo/3")).Content.ReadAsStringAsync();
        Assert.Contains("Incluso nel piano Avanzato", moduloBase);            // le vede, bloccate
        Assert.DoesNotContain("In arrivo", moduloBase);                         // senza svelare altro
        var paginaBase = await (await basic.GetAsync("/lezione/3.1")).Content.ReadAsStringAsync();
        Assert.Contains("data-lock", paginaBase);
        Assert.DoesNotContain("data-in-arrivo", paginaBase);

        // il banner "Riprendi da qui" non porta mai a una lezione vuota (la scheda nello scaffale invece c'è, "In arrivo")
        var home = await (await avanzato.GetAsync("/")).Content.ReadAsStringAsync();
        var i = home.IndexOf("class=\"hero", StringComparison.Ordinal);
        var banner = home.Substring(i, home.IndexOf("</section>", i, StringComparison.Ordinal) - i);
        Assert.DoesNotContain("/lezione/3.1", banner);
        Assert.True((await Svc(f).ImpostaPubblicataAsync(id, false)).Ok);       // nascondere si può sempre
    }

    [Fact]
    public async Task Sposta_una_lezione_su_e_giu_dentro_il_modulo()
    {
        using var f = Nuova();
        var numeri = async () => (await Svc(f).ElencoAsync()).Single(m => m.Codice == "2").Lezioni.Select(l => l.Numero).ToList();
        Assert.Equal(["2.1", "2.2", "2.3", "2.4"], await numeri());

        await Svc(f).SpostaLezioneAsync(await LezioneAsync(f, "2.3"), -1);
        Assert.Equal(["2.1", "2.3", "2.2", "2.4"], await numeri());   // il numero resta: cambia solo la posizione
        await Svc(f).SpostaLezioneAsync(await LezioneAsync(f, "2.1"), -1); // già prima
        await Svc(f).SpostaLezioneAsync(await LezioneAsync(f, "2.4"), 1);  // già ultima
        Assert.Equal(["2.1", "2.3", "2.2", "2.4"], await numeri());
    }

    [Fact]
    public async Task Spostare_una_lezione_in_un_altro_modulo_la_rinumera_ma_il_video_continua_a_funzionare()
    {
        using var f = Nuova();
        await f.PreparaLezioneAsync("0.1", true);
        await f.CreaStudenteAsync("base@test.it", Piano.Base);
        var id = await LezioneAsync(f, "0.1");

        Assert.True((await Svc(f).SpostaInModuloAsync(id, await ModuloAsync(f, "2"))).Ok);

        var l = await f.WithDbAsync((db, _) => db.Lezioni.Include(x => x.Modulo).AsNoTracking().SingleAsync(x => x.Id == id));
        Assert.Equal("2.5", l.Numero);
        Assert.Equal("2", l.Modulo!.Codice);
        Assert.Equal("0.1", l.Cartella);
        var altri = await f.WithDbAsync((db, _) => db.Lezioni.AsNoTracking().Where(x => x.ModuloId == l.ModuloId && x.Id != id).Select(x => x.Ordine).ToListAsync());
        Assert.True(l.Ordine > altri.Max()); // in coda al nuovo modulo

        using var c = await HttpHelpers.ClientLoggatoAsync(f, "base@test.it");
        var html = await (await c.GetAsync("/lezione/2.5")).Content.ReadAsStringAsync();
        Assert.Contains("data-player", html);
        var tok = System.Text.RegularExpressions.Regex.Match(html, "data-src=\"(/video/[^\"]+/master\\.m3u8)\"").Groups[1].Value;
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync(tok)).StatusCode);              // i file non si sono mossi
        Assert.Contains("poster=\"/poster/2.5?v=", html);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/poster/2.5")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync("/lezione/0.1")).StatusCode); // il vecchio indirizzo non esiste più
    }

    [Fact]
    public async Task Elimina_lezione_toglie_riga_allegati_avanzamenti_e_file_ma_non_tocca_le_altre()
    {
        using var f = Nuova();
        await f.PreparaLezioneAsync("1.1", true);
        await f.PreparaLezioneAsync("1.2", true);
        var s = await f.CreaStudenteAsync("a@test.it", Piano.Base);
        var id = await LezioneAsync(f, "1.1");
        await f.WithDbAsync(async (db, _) =>
        {
            var av = Avanzamento.Create(s.Id, id, DateTime.UtcNow); av.SecondiVisti = 50;
            db.Avanzamenti.Add(av); await db.SaveChangesAsync();
        });

        Assert.True((await Svc(f).EliminaLezioneAsync(id)).Ok);

        Assert.False(await f.WithDbAsync((db, _) => db.Lezioni.AnyAsync(l => l.Id == id)));
        Assert.Equal(0, await f.WithDbAsync((db, _) => db.Allegati.CountAsync(a => a.LezioneId == id)));
        Assert.Equal(0, await f.WithDbAsync((db, _) => db.Avanzamenti.CountAsync(a => a.LezioneId == id)));
        Assert.False(Directory.Exists(Path.Combine(f.VideoRoot, "1.1")));
        Assert.False(Directory.Exists(Path.Combine(f.AllegatiRoot, "1.1")));
        Assert.False(File.Exists(Path.Combine(f.VideoRoot, "_poster", "1.1.jpg")));
        // l'altra lezione è intatta
        Assert.True(File.Exists(Path.Combine(f.VideoRoot, "1.2", "master.m3u8")));
        Assert.True(File.Exists(Path.Combine(f.AllegatiRoot, "1.2", "appunti.pdf")));
        Assert.True(File.Exists(Path.Combine(f.VideoRoot, "_poster", "1.2.jpg")));
        Assert.Equal(1, await f.WithDbAsync((db, _) => db.Allegati.CountAsync()));
    }

    // ------------------------------------------------------------------ allegati

    [Fact]
    public async Task Aggiungi_allegato_salva_il_file_con_nome_pulito_e_la_riga()
    {
        using var f = Nuova();
        var id = await LezioneAsync(f, "1.3");
        var cartella = (await f.WithDbAsync((db, _) => db.Lezioni.AsNoTracking().SingleAsync(l => l.Id == id))).Cartella;

        var e = await Svc(f).AggiungiAllegatoAsync(id, "Progetto Calcolatrice È fatto.PDF", new MemoryStream(new byte[1500]));
        Assert.True(e.Ok, e.Errore);

        var a = await f.WithDbAsync((db, _) => db.Allegati.AsNoTracking().SingleAsync(x => x.LezioneId == id));
        Assert.Equal($"{cartella}/progetto-calcolatrice-e-fatto.pdf", a.PercorsoRelativo);
        Assert.Equal(1500, a.DimensioneByte);
        Assert.Equal("Progetto Calcolatrice È fatto.PDF", a.NomeFileDownload);
        Assert.True(File.Exists(Path.Combine(f.AllegatiRoot, cartella, "progetto-calcolatrice-e-fatto.pdf")));
    }

    [Fact]
    public async Task Allegati_con_lo_stesso_nome_non_si_sovrascrivono()
    {
        using var f = Nuova();
        var id = await LezioneAsync(f, "1.3");
        await Svc(f).AggiungiAllegatoAsync(id, "appunti.pdf", new MemoryStream([1]));
        await Svc(f).AggiungiAllegatoAsync(id, "appunti.pdf", new MemoryStream([2, 2]));
        var percorsi = await f.WithDbAsync((db, _) => db.Allegati.AsNoTracking().Where(a => a.LezioneId == id).OrderBy(a => a.Ordine).Select(a => a.PercorsoRelativo).ToListAsync());
        Assert.Equal(2, percorsi.Distinct().Count());
        Assert.All(percorsi, p => Assert.True(File.Exists(Path.Combine(f.AllegatiRoot, p.Replace('/', Path.DirectorySeparatorChar)))));
    }

    [Theory]
    [InlineData("virus.exe")]
    [InlineData("pagina.html")]
    [InlineData("script.js")]
    [InlineData("senza-estensione")]
    public async Task Tipi_di_file_non_ammessi_come_allegato_sono_rifiutati(string nome)
    {
        using var f = Nuova();
        var id = await LezioneAsync(f, "1.3");
        var e = await Svc(f).AggiungiAllegatoAsync(id, nome, new MemoryStream([1, 2, 3]));
        Assert.False(e.Ok);
        Assert.Equal(0, await f.WithDbAsync((db, _) => db.Allegati.CountAsync()));
    }

    [Fact]
    public async Task Un_nome_file_con_percorso_non_esce_dalla_cartella_degli_allegati()
    {
        using var f = Nuova();
        var id = await LezioneAsync(f, "1.3");
        var e = await Svc(f).AggiungiAllegatoAsync(id, "../../../etc/appunti.pdf", new MemoryStream([1]));
        Assert.True(e.Ok);
        var a = await f.WithDbAsync((db, _) => db.Allegati.AsNoTracking().SingleAsync());
        Assert.DoesNotContain("..", a.PercorsoRelativo);
        Assert.StartsWith(Path.GetFullPath(f.AllegatiRoot), Path.GetFullPath(Path.Combine(f.AllegatiRoot, a.PercorsoRelativo)));
        Assert.Empty(Directory.GetFiles(f.Root, "appunti.pdf", SearchOption.TopDirectoryOnly));
    }

    [Fact]
    public async Task File_vuoto_come_allegato_e_rifiutato_e_non_lascia_nulla_su_disco()
    {
        using var f = Nuova();
        var id = await LezioneAsync(f, "1.3");
        Assert.False((await Svc(f).AggiungiAllegatoAsync(id, "vuoto.pdf", new MemoryStream())).Ok);
        Assert.Equal(0, await f.WithDbAsync((db, _) => db.Allegati.CountAsync()));
        Assert.Empty(Directory.Exists(f.AllegatiRoot) ? Directory.GetFiles(f.AllegatiRoot, "*", SearchOption.AllDirectories) : []);
    }

    [Fact]
    public async Task Elimina_allegato_toglie_riga_e_file_rinomina_cambia_solo_il_nome_mostrato()
    {
        using var f = Nuova();
        await f.PreparaLezioneAsync("1.1", true);
        var a = await f.WithDbAsync((db, _) => db.Allegati.AsNoTracking().SingleAsync());
        Assert.True((await Svc(f).RinominaAllegatoAsync(a.Id, "Dispensa")).Ok);
        Assert.Equal("Dispensa", (await f.WithDbAsync((db, _) => db.Allegati.AsNoTracking().SingleAsync())).NomeVisualizzato);
        Assert.False((await Svc(f).RinominaAllegatoAsync(a.Id, " ")).Ok);

        Assert.True((await Svc(f).EliminaAllegatoAsync(a.Id)).Ok);
        Assert.Equal(0, await f.WithDbAsync((db, _) => db.Allegati.CountAsync()));
        Assert.False(File.Exists(Path.Combine(f.AllegatiRoot, "1.1", "appunti.pdf")));
    }

    // ------------------------------------------------------------------ sottotitoli

    private const string Srt = "1\r\n00:00:01,000 --> 00:00:02,500\r\nCiao a tutti\r\n\r\n2\r\n00:00:03,000 --> 00:00:04,000\r\nSecondo\r\n";

    [Fact]
    public async Task Sottotitoli_su_lezione_con_video_diventano_subito_vtt()
    {
        using var f = Nuova();
        await f.PreparaLezioneAsync("1.1", true);
        var id = await LezioneAsync(f, "1.1");
        Assert.True((await Svc(f).SalvaSottotitoliAsync(id, Testo(Srt))).Ok);
        var vtt = await File.ReadAllTextAsync(Path.Combine(f.VideoRoot, "1.1", "sottotitoli.vtt"));
        Assert.StartsWith("WEBVTT", vtt);
        Assert.Contains("00:00:01.000 --> 00:00:02.500", vtt);
        Assert.Equal("sottotitoli.vtt", (await f.WithDbAsync((db, _) => db.Lezioni.AsNoTracking().SingleAsync(l => l.Id == id))).FileSottotitoli);
    }

    [Theory]
    [InlineData("questo non è un file srt")]
    [InlineData("")]
    public async Task File_che_non_e_srt_e_rifiutato(string contenuto)
    {
        using var f = Nuova();
        Assert.False((await Svc(f).SalvaSottotitoliAsync(await LezioneAsync(f, "1.1"), Testo(contenuto))).Ok);
    }

    // ------------------------------------------------------------------ video e conversione

    private static Stream FintoVideo(int kb = 4) => new MemoryStream(Encoding.UTF8.GetBytes("VIDEO" + new string('x', kb * 1024)));

    [Fact]
    public async Task Caricare_un_video_lo_mette_in_coda_e_il_lavoratore_lo_converte_e_pubblica_il_risultato()
    {
        using var f = Nuova();
        await f.CreaStudenteAsync("base@test.it", Piano.Base);
        Assert.True((await Svc(f).CreaLezioneAsync(await ModuloAsync(f, "2"), "Nuova", Piano.Base)).Ok);
        var l = await f.WithDbAsync((db, _) => db.Lezioni.AsNoTracking().SingleAsync(x => x.Cartella.StartsWith("l")));

        Assert.True((await Svc(f).SalvaSottotitoliAsync(l.Id, Testo(Srt))).Ok);           // prima i sottotitoli: restano in attesa
        var e = await Conv(f).SalvaVideoAsync(l.Id, "lezione finale.MP4", FintoVideo(), 4101);
        Assert.True(e.Ok, e.Errore);

        var job = await f.WithDbAsync((db, _) => db.Lavorazioni.AsNoTracking().SingleAsync());
        Assert.Equal(StatoLavorazione.InCoda, job.Stato);
        Assert.Equal("lezione finale.MP4", job.NomeFile);
        Assert.True(File.Exists(Path.Combine(f.LavoroRoot, l.Id.ToString("N"), "sorgente.mp4")));

        Assert.True(await Conv(f).ProcessaProssimaAsync(CancellationToken.None));
        Assert.False(await Conv(f).ProcessaProssimaAsync(CancellationToken.None));         // coda vuota

        var dopo = await f.WithDbAsync((db, _) => db.Lezioni.AsNoTracking().SingleAsync(x => x.Id == l.Id));
        Assert.Equal(l.Cartella, dopo.CartellaHls);
        Assert.Equal(120, dopo.DurataSecondi);
        Assert.Equal("sottotitoli.vtt", dopo.FileSottotitoli);
        Assert.True(File.Exists(Path.Combine(f.VideoRoot, l.Cartella, "master.m3u8")));
        Assert.True(File.Exists(Path.Combine(f.VideoRoot, l.Cartella, "sottotitoli.vtt")));
        Assert.False(File.Exists(Path.Combine(f.VideoRoot, "_poster", l.Cartella + ".jpg")));   // niente fotogramma del video: la copertina è una scelta di grafica
        Assert.False(Directory.Exists(Path.Combine(f.LavoroRoot, l.Id.ToString("N"))));    // sorgente ripulita
        Assert.Empty(Directory.GetDirectories(f.VideoRoot, ".in-*"));                      // niente cartelle temporanee
        var fine = await f.WithDbAsync((db, _) => db.Lavorazioni.AsNoTracking().SingleAsync());
        Assert.Equal((StatoLavorazione.Completata, 100), (fine.Stato, fine.Percentuale));

        // pubblicata, la lezione appena creata si guarda come le altre
        Assert.True((await Svc(f).ImpostaPubblicataAsync(l.Id, true)).Ok);
        using var c = await HttpHelpers.ClientLoggatoAsync(f, "base@test.it");
        Assert.Contains("data-player", await (await c.GetAsync("/lezione/" + dopo.Numero)).Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("virus.exe")]
    [InlineData("documento.pdf")]
    [InlineData("senza")]
    public async Task Estensioni_non_video_sono_rifiutate_subito(string nome)
    {
        using var f = Nuova();
        var e = await Conv(f).SalvaVideoAsync(await LezioneAsync(f, "1.1"), nome, FintoVideo(), 100);
        Assert.False(e.Ok);
        Assert.Equal(0, await f.WithDbAsync((db, _) => db.Lavorazioni.CountAsync()));
    }

    [Fact]
    public async Task Un_file_che_non_e_un_video_vero_viene_scartato_senza_lasciare_nulla()
    {
        using var f = Nuova();
        var id = await LezioneAsync(f, "1.1");
        var e = await Conv(f).SalvaVideoAsync(id, "finto.mp4", new MemoryStream(Encoding.UTF8.GetBytes("non sono un video")), 17);
        Assert.False(e.Ok);
        Assert.Equal(0, await f.WithDbAsync((db, _) => db.Lavorazioni.CountAsync()));
        Assert.Empty(Directory.Exists(f.LavoroRoot) ? Directory.GetFiles(f.LavoroRoot, "*", SearchOption.AllDirectories) : []);
    }

    [Fact]
    public async Task Un_secondo_video_mentre_il_primo_e_in_coda_e_rifiutato_e_la_lezione_non_si_elimina()
    {
        using var f = Nuova();
        var id = await LezioneAsync(f, "1.1");
        Assert.True((await Conv(f).SalvaVideoAsync(id, "a.mp4", FintoVideo(), 4101)).Ok);
        Assert.False((await Conv(f).SalvaVideoAsync(id, "b.mp4", FintoVideo(), 4101)).Ok);
        Assert.False((await Svc(f).EliminaLezioneAsync(id)).Ok);                            // conversione attiva: non si cancella
        Assert.True(await f.WithDbAsync((db, _) => db.Lezioni.AnyAsync(l => l.Id == id)));
    }

    [Fact]
    public async Task Video_per_una_lezione_inesistente_e_rifiutato()
        => Assert.False((await Conv(Nuova()).SalvaVideoAsync(Guid.NewGuid(), "a.mp4", FintoVideo(), 100)).Ok);

    [Fact]
    public async Task Se_la_conversione_fallisce_si_vede_l_errore_e_il_video_precedente_resta_com_era()
    {
        using var f = Nuova();
        await f.PreparaLezioneAsync("1.1", true);                                          // ha già un video
        var id = await LezioneAsync(f, "1.1");
        await File.WriteAllTextAsync(Path.Combine(f.VideoRoot, "1.1", "vecchio.txt"), "vecchio");

        f.Media.FallisciConversione = true;
        Assert.True((await Conv(f).SalvaVideoAsync(id, "nuovo.mp4", FintoVideo(), 4101)).Ok);
        Assert.True(await Conv(f).ProcessaProssimaAsync(CancellationToken.None));

        var job = await f.WithDbAsync((db, _) => db.Lavorazioni.AsNoTracking().SingleAsync());
        Assert.Equal(StatoLavorazione.Errore, job.Stato);
        Assert.Contains("errore finto", job.Messaggio);
        Assert.True(File.Exists(Path.Combine(f.VideoRoot, "1.1", "vecchio.txt")));         // il vecchio video è intatto
        Assert.True(File.Exists(Path.Combine(f.VideoRoot, "1.1", "master.m3u8")));
        Assert.Empty(Directory.GetDirectories(f.VideoRoot, ".in-*"));
        Assert.Empty(Directory.GetDirectories(f.VideoRoot, ".old-*"));
        Assert.Equal("1.1", (await f.WithDbAsync((db, _) => db.Lezioni.AsNoTracking().SingleAsync(l => l.Id == id))).CartellaHls);

        // dopo un errore si può riprovare
        f.Media.FallisciConversione = false;
        Assert.True((await Conv(f).SalvaVideoAsync(id, "nuovo.mp4", FintoVideo(), 4101)).Ok);
    }

    [Fact]
    public async Task Sostituire_un_video_che_riesce_rimpiazza_la_cartella_e_toglie_il_vecchio()
    {
        using var f = Nuova();
        await f.PreparaLezioneAsync("1.1", true);
        var id = await LezioneAsync(f, "1.1");
        await File.WriteAllTextAsync(Path.Combine(f.VideoRoot, "1.1", "vecchio.txt"), "vecchio");
        Assert.True((await Conv(f).SalvaVideoAsync(id, "nuovo.mp4", FintoVideo(), 4101)).Ok);
        await Conv(f).ProcessaProssimaAsync(CancellationToken.None);
        Assert.False(File.Exists(Path.Combine(f.VideoRoot, "1.1", "vecchio.txt")));
        Assert.True(File.Exists(Path.Combine(f.VideoRoot, "1.1", "master.m3u8")));
        Assert.Empty(Directory.GetDirectories(f.VideoRoot, ".old-*"));
    }

    [Fact]
    public async Task Dopo_un_riavvio_le_conversioni_a_meta_tornano_in_coda()
    {
        using var f = Nuova();
        var id = await LezioneAsync(f, "1.1");
        Assert.True((await Conv(f).SalvaVideoAsync(id, "a.mp4", FintoVideo(), 4101)).Ok);
        await f.WithDbAsync(async (db, _) => { var j = await db.Lavorazioni.SingleAsync(); j.Stato = StatoLavorazione.InCorso; j.Percentuale = 63; await db.SaveChangesAsync(); });

        await Conv(f).RiprendiInterrotteAsync(CancellationToken.None);

        var j2 = await f.WithDbAsync((db, _) => db.Lavorazioni.AsNoTracking().SingleAsync());
        Assert.Equal((StatoLavorazione.InCoda, 0), (j2.Stato, j2.Percentuale));
        Assert.True(await Conv(f).ProcessaProssimaAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Le_conversioni_vanno_una_alla_volta_nell_ordine_di_arrivo()
    {
        using var f = Nuova();
        var a = await LezioneAsync(f, "1.1"); var b = await LezioneAsync(f, "1.2");
        await Conv(f).SalvaVideoAsync(a, "a.mp4", FintoVideo(), 4101);
        await Task.Delay(20);
        await Conv(f).SalvaVideoAsync(b, "b.mp4", FintoVideo(), 4101);

        await Conv(f).ProcessaProssimaAsync(CancellationToken.None);
        var stati = await f.WithDbAsync((db, _) => db.Lavorazioni.AsNoTracking().ToDictionaryAsync(j => j.LezioneId, j => j.Stato));
        Assert.Equal(StatoLavorazione.Completata, stati[a]);
        Assert.Equal(StatoLavorazione.InCoda, stati[b]);
    }

    // ------------------------------------------------------------------ import dal PC e lezioni rinumerate

    [Fact]
    public async Task L_import_dal_pc_non_duplica_una_lezione_rinumerata_o_spostata()
    {
        using var f = Nuova();
        var dir = Path.Combine(f.VideoRoot, "2.3");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "master.m3u8"), "#EXTM3U\n");
        File.WriteAllText(Path.Combine(dir, "manifest.json"), "{\"numero\":\"2.3\",\"titoloCartella\":\"Memoria\",\"durataSecondi\":100,\"hls\":{\"master\":\"master.m3u8\"},\"allegati\":[]}");

        await Svc(f).SpostaInModuloAsync(await LezioneAsync(f, "2.3"), await ModuloAsync(f, "4")); // 2.3 → 4.2

        var righe = await f.WithDbAsync(async (db, sp) => await sp.GetRequiredService<GECO.Corso.Infrastructure.Services.ImportService>().ScanAsync());
        var riga = Assert.Single(righe);
        Assert.Equal(GECO.Corso.Infrastructure.Services.StatoImport.Errore, riga.Stato);
        Assert.Contains("rinumerata", riga.Dettaglio);
    }
}
