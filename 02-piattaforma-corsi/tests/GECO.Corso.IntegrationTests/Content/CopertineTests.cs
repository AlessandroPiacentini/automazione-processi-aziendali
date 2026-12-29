using System.Net;
using GECO.Corso.Domain.Enums;
using GECO.Corso.Infrastructure.Content;
using GECO.Corso.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GECO.Corso.IntegrationTests.Content;

/// <summary>Copertina di un modulo: scelta dall'admin, mostrata in home al posto del segnaposto.</summary>
public class CopertineTests
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10];
    private static readonly byte[] Jpg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 16, 0x4A, 0x46, 0x49, 0x46, 0, 1, 1, 0];
    private static readonly byte[] Webp = [(byte)'R', (byte)'I', (byte)'F', (byte)'F', 0, 0, 0, 0, (byte)'W', (byte)'E', (byte)'B', (byte)'P', 1, 2];

    private static CorsoWebApplicationFactory Nuova()
    {
        var f = new CorsoWebApplicationFactory();
        _ = f.NewClient();
        return f;
    }

    private static ContenutiService Svc(CorsoWebApplicationFactory f) => f.Services.GetRequiredService<ContenutiService>();
    private static Task<Guid> ModuloAsync(CorsoWebApplicationFactory f, string codice)
        => f.WithDbAsync((db, _) => db.Moduli.Where(m => m.Codice == codice).Select(m => m.Id).SingleAsync());
    private static Task<string?> CopertinaAsync(CorsoWebApplicationFactory f, string codice)
        => f.WithDbAsync((db, _) => db.Moduli.AsNoTracking().Where(m => m.Codice == codice).Select(m => m.Copertina).SingleAsync());
    private static string Cartella(CorsoWebApplicationFactory f) => Path.Combine(f.VideoRoot, "_copertine");

    [Theory]
    [InlineData("grafica.png", ".png", "image/png")]
    [InlineData("foto.JPG", ".jpg", "image/jpeg")]
    [InlineData("web.webp", ".webp", "image/webp")]
    public async Task Carica_una_copertina_valida_e_la_serve_a_chi_ha_accesso(string nome, string ext, string tipo)
    {
        using var f = Nuova();
        await f.CreaStudenteAsync("s@test.it", Piano.Base);
        var corpo = ext == ".png" ? Png : ext == ".jpg" ? Jpg : Webp;

        var e = await Svc(f).SalvaCopertinaAsync(await ModuloAsync(f, "2"), nome, new MemoryStream(corpo));

        Assert.True(e.Ok, e.Errore);
        var file = await CopertinaAsync(f, "2");
        Assert.NotNull(file);
        Assert.EndsWith(ext, file);
        Assert.True(PercorsiLezione.CopertinaOk(file));
        Assert.Equal(corpo, await File.ReadAllBytesAsync(Path.Combine(Cartella(f), file!)));

        using var c = await HttpHelpers.ClientLoggatoAsync(f, "s@test.it");
        var r = await c.GetAsync("/copertina/2");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(tipo, r.Content.Headers.ContentType!.MediaType);
        Assert.Equal(corpo, await r.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task La_copertina_non_si_vede_senza_accesso_e_senza_copertina_e_404()
    {
        using var f = Nuova();
        await Svc(f).SalvaCopertinaAsync(await ModuloAsync(f, "2"), "a.png", new MemoryStream(Png));
        var anonimo = await f.NewClient().GetAsync("/copertina/2");
        Assert.Equal(HttpStatusCode.Unauthorized, anonimo.StatusCode);                 // file: 401, niente redirect

        await f.CreaStudenteAsync("s@test.it", Piano.Base);
        using var c = await HttpHelpers.ClientLoggatoAsync(f, "s@test.it");
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync("/copertina/3")).StatusCode);   // modulo senza copertina
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync("/copertina/zzz")).StatusCode); // modulo inesistente
    }

    [Theory]
    [InlineData("immagine.gif")]
    [InlineData("immagine.svg")]
    [InlineData("immagine")]
    [InlineData("script.png.exe")]
    public async Task Le_estensioni_non_ammesse_sono_rifiutate(string nome)
    {
        using var f = Nuova();
        var e = await Svc(f).SalvaCopertinaAsync(await ModuloAsync(f, "2"), nome, new MemoryStream(Png));
        Assert.False(e.Ok);
        Assert.Null(await CopertinaAsync(f, "2"));
    }

    [Fact]
    public async Task Un_file_che_non_e_un_immagine_e_rifiutato_anche_con_l_estensione_giusta()
    {
        using var f = Nuova();
        var m = await ModuloAsync(f, "2");
        var html = "<html><script>alert(1)</script></html>"u8.ToArray();
        Assert.False((await Svc(f).SalvaCopertinaAsync(m, "finta.png", new MemoryStream(html))).Ok);
        Assert.False((await Svc(f).SalvaCopertinaAsync(m, "vuota.png", new MemoryStream([]))).Ok);
        Assert.Null(await CopertinaAsync(f, "2"));
        Assert.False(Directory.Exists(Cartella(f)) && Directory.GetFiles(Cartella(f)).Length > 0);
    }

    [Fact]
    public async Task Oltre_8_MB_e_rifiutata()
    {
        using var f = Nuova();
        var grande = new byte[(int)ContenutiService.MaxCopertinaByte + 10];
        Array.Copy(Png, grande, Png.Length);
        var e = await Svc(f).SalvaCopertinaAsync(await ModuloAsync(f, "2"), "grande.png", new MemoryStream(grande));
        Assert.False(e.Ok);
        Assert.Contains("8 MB", e.Errore);
        Assert.Null(await CopertinaAsync(f, "2"));
    }

    [Fact]
    public async Task Un_modulo_inesistente_non_lascia_file_in_giro()
    {
        using var f = Nuova();
        var e = await Svc(f).SalvaCopertinaAsync(Guid.NewGuid(), "a.png", new MemoryStream(Png));
        Assert.False(e.Ok);
        Assert.False(Directory.Exists(Cartella(f)) && Directory.GetFiles(Cartella(f)).Length > 0);
    }

    [Fact]
    public async Task Sostituire_la_copertina_cancella_la_vecchia_e_cambia_il_nome()
    {
        using var f = Nuova();
        var m = await ModuloAsync(f, "2");
        await Svc(f).SalvaCopertinaAsync(m, "a.png", new MemoryStream(Png));
        var prima = (await CopertinaAsync(f, "2"))!;
        await Svc(f).SalvaCopertinaAsync(m, "b.jpg", new MemoryStream(Jpg));
        var dopo = (await CopertinaAsync(f, "2"))!;

        Assert.NotEqual(prima, dopo);                                   // nome nuovo: il browser non tiene l'immagine vecchia
        Assert.False(File.Exists(Path.Combine(Cartella(f), prima)));
        Assert.True(File.Exists(Path.Combine(Cartella(f), dopo)));
    }

    [Fact]
    public async Task Rimuovere_la_copertina_cancella_il_file()
    {
        using var f = Nuova();
        var m = await ModuloAsync(f, "2");
        await Svc(f).SalvaCopertinaAsync(m, "a.png", new MemoryStream(Png));
        var nome = (await CopertinaAsync(f, "2"))!;

        Assert.True((await Svc(f).RimuoviCopertinaAsync(m)).Ok);

        Assert.Null(await CopertinaAsync(f, "2"));
        Assert.False(File.Exists(Path.Combine(Cartella(f), nome)));
    }

    [Fact]
    public async Task Eliminare_il_modulo_cancella_anche_la_copertina()
    {
        using var f = Nuova();
        Assert.True((await Svc(f).CreaModuloAsync("9", "Nuovo")).Ok);
        var m = await ModuloAsync(f, "9");
        await Svc(f).SalvaCopertinaAsync(m, "a.png", new MemoryStream(Png));
        var nome = (await CopertinaAsync(f, "9"))!;

        Assert.True((await Svc(f).EliminaModuloAsync(m, false)).Ok);
        Assert.False(File.Exists(Path.Combine(Cartella(f), nome)));
    }

    [Theory]
    [InlineData("../../segreto.png")]
    [InlineData("..\\segreto.png")]
    [InlineData("a/b.png")]
    [InlineData("nome-con-trattino.png")]
    [InlineData("MAIUSCOLO.png")]
    [InlineData("file.html")]
    public async Task Un_nome_di_copertina_manomesso_nel_database_non_esce_dalla_cartella(string cattivo)
    {
        using var f = Nuova();
        await f.CreaStudenteAsync("s@test.it", Piano.Base);
        Directory.CreateDirectory(Path.Combine(f.Root, "video"));
        await File.WriteAllBytesAsync(Path.Combine(f.Root, "segreto.png"), Png);
        await f.WithDbAsync(async (db, _) =>
        {
            db.Moduli.Single(m => m.Codice == "2").ImpostaCopertina(cattivo);
            await db.SaveChangesAsync();
            return 0;
        });

        using var c = await HttpHelpers.ClientLoggatoAsync(f, "s@test.it");
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync("/copertina/2")).StatusCode);
        // e la home non si rompe
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/")).StatusCode);
    }

    [Fact]
    public async Task La_home_mostra_la_copertina_dove_c_e_e_un_segnaposto_dove_manca()
    {
        using var f = Nuova();
        await f.CreaStudenteAsync("s@test.it", Piano.Pro);
        await f.WithDbAsync(async (db, _) =>
        {
            foreach (var l in db.Lezioni.Where(l => l.Numero == "1.1" || l.Numero == "2.1")) l.Pubblicata = true;
            await db.SaveChangesAsync();
            return 0;
        });
        await Svc(f).SalvaCopertinaAsync(await ModuloAsync(f, "2"), "a.png", new MemoryStream(Png));
        var nome = (await CopertinaAsync(f, "2"))!;
        using var c = await HttpHelpers.ClientLoggatoAsync(f, "s@test.it");

        var home = await (await c.GetAsync("/")).Content.ReadAsStringAsync();

        Assert.Contains($"src=\"/copertina/2?v={nome}\"", home);
        Assert.Contains("mcard-ph", home);                              // il modulo 1 non ha copertina
        Assert.Contains("href=\"/modulo/1\"", home);
        Assert.Contains("href=\"/modulo/2\"", home);
        Assert.DoesNotContain("class=\"lcard", home);                   // la home non mostra più le anteprime delle lezioni
    }

    // ------------------------------------------------------------------ endpoint di caricamento

    private static HttpRequestMessage Post(Guid modulo, byte[] corpo, string nome, bool intestazione = true)
    {
        var r = new HttpRequestMessage(HttpMethod.Post, $"/admin/api/moduli/{modulo}/copertina") { Content = new ByteArrayContent(corpo) };
        if (intestazione) r.Headers.Add("X-Corso-Upload", "1");
        r.Headers.Add("X-File-Name", Uri.EscapeDataString(nome));
        return r;
    }

    [Fact]
    public async Task L_endpoint_carica_solo_per_gli_admin_con_l_intestazione()
    {
        using var f = Nuova();
        await f.CreaStudenteAsync("admin@test.it", Piano.Pro, admin: true);
        await f.CreaStudenteAsync("studente@test.it", Piano.Pro);
        var m = await ModuloAsync(f, "2");

        using var admin = await HttpHelpers.ClientLoggatoAsync(f, "admin@test.it");
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.SendAsync(Post(m, Png, "a.png", intestazione: false))).StatusCode);
        Assert.Null(await CopertinaAsync(f, "2"));
        Assert.Equal(HttpStatusCode.OK, (await admin.SendAsync(Post(m, Png, "a.png"))).StatusCode);
        Assert.NotNull(await CopertinaAsync(f, "2"));

        var rifiuto = await admin.SendAsync(Post(m, "non un'immagine"u8.ToArray(), "b.png"));
        Assert.Equal(HttpStatusCode.BadRequest, rifiuto.StatusCode);
        Assert.Contains("immagine", await rifiuto.Content.ReadAsStringAsync());

        using var studente = await HttpHelpers.ClientLoggatoAsync(f, "studente@test.it");
        Assert.Equal(HttpStatusCode.Forbidden, (await studente.SendAsync(Post(m, Png, "c.png"))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await f.NewClient().SendAsync(Post(m, Png, "d.png"))).StatusCode);
    }

    // ------------------------------------------------------------------ copertina della lezione (il poster)

    private static Task<Guid> LezioneAsync(CorsoWebApplicationFactory f, string numero)
        => f.WithDbAsync((db, _) => db.Lezioni.Where(l => l.Numero == numero).Select(l => l.Id).SingleAsync());
    private static string PosterPath(CorsoWebApplicationFactory f, string cartella) => Path.Combine(f.VideoRoot, "_poster", cartella + ".jpg");

    [Fact]
    public async Task Carica_la_copertina_di_una_lezione_e_gli_studenti_la_vedono_come_poster()
    {
        using var f = Nuova();
        await f.CreaStudenteAsync("s@test.it", Piano.Base);
        await f.WithDbAsync(async (db, _) => { db.Lezioni.Single(l => l.Numero == "1.1").Pubblicata = true; await db.SaveChangesAsync(); return 0; });
        var id = await LezioneAsync(f, "1.1");

        var e = await Svc(f).SalvaCopertinaLezioneAsync(id, "bella.JPG", new MemoryStream(Jpg));
        Assert.True(e.Ok, e.Errore);
        Assert.Equal(Jpg, await File.ReadAllBytesAsync(PosterPath(f, "1.1")));
        Assert.Empty(Directory.GetFiles(Path.Combine(f.VideoRoot, "_poster"), "*.nuovo"));      // nessun file a metà

        using var c = await HttpHelpers.ClientLoggatoAsync(f, "s@test.it");
        var r = await c.GetAsync("/poster/1.1");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("image/jpeg", r.Content.Headers.ContentType!.MediaType);
        Assert.Equal(Jpg, await r.Content.ReadAsByteArrayAsync());

        // sostituirla cambia il file
        var altra = Jpg.Concat(new byte[] { 9, 9, 9 }).ToArray();
        Assert.True((await Svc(f).SalvaCopertinaLezioneAsync(id, "altra.jpg", new MemoryStream(altra))).Ok);
        Assert.Equal(altra, await File.ReadAllBytesAsync(PosterPath(f, "1.1")));

        Assert.True((await Svc(f).RimuoviCopertinaLezioneAsync(id)).Ok);
        Assert.False(File.Exists(PosterPath(f, "1.1")));
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync("/poster/1.1")).StatusCode);
    }

    [Fact]
    public async Task La_copertina_di_una_lezione_rifiuta_png_falsi_e_file_troppo_grandi()
    {
        using var f = Nuova();
        var id = await LezioneAsync(f, "1.1");
        Assert.False((await Svc(f).SalvaCopertinaLezioneAsync(id, "a.png", new MemoryStream(Png))).Ok);
        Assert.False((await Svc(f).SalvaCopertinaLezioneAsync(id, "a.jpg", new MemoryStream(Png))).Ok);          // estensione jpg ma dentro è un png
        Assert.False((await Svc(f).SalvaCopertinaLezioneAsync(id, "a.jpg", new MemoryStream([]))).Ok);
        var grande = new byte[(int)ContenutiService.MaxCopertinaByte + 10]; Array.Copy(Jpg, grande, Jpg.Length);
        Assert.False((await Svc(f).SalvaCopertinaLezioneAsync(id, "g.jpg", new MemoryStream(grande))).Ok);
        Assert.False((await Svc(f).SalvaCopertinaLezioneAsync(Guid.NewGuid(), "a.jpg", new MemoryStream(Jpg))).Ok);
        Assert.False(File.Exists(PosterPath(f, "1.1")));
    }

    [Fact]
    public async Task L_endpoint_della_copertina_di_lezione_e_solo_per_admin()
    {
        using var f = Nuova();
        await f.CreaStudenteAsync("admin@test.it", Piano.Pro, admin: true);
        await f.CreaStudenteAsync("studente@test.it", Piano.Pro);
        var id = await LezioneAsync(f, "1.1");
        string Url() => $"/admin/api/lezioni/{id}/copertina";
        HttpRequestMessage Rich(byte[] b, bool h = true)
        {
            var r = new HttpRequestMessage(HttpMethod.Post, Url()) { Content = new ByteArrayContent(b) };
            if (h) r.Headers.Add("X-Corso-Upload", "1");
            r.Headers.Add("X-File-Name", "c.jpg");
            return r;
        }

        using var admin = await HttpHelpers.ClientLoggatoAsync(f, "admin@test.it");
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.SendAsync(Rich(Jpg, h: false))).StatusCode);
        Assert.False(File.Exists(PosterPath(f, "1.1")));
        Assert.Equal(HttpStatusCode.OK, (await admin.SendAsync(Rich(Jpg))).StatusCode);
        Assert.True(File.Exists(PosterPath(f, "1.1")));
        using var studente = await HttpHelpers.ClientLoggatoAsync(f, "studente@test.it");
        Assert.Equal(HttpStatusCode.Forbidden, (await studente.SendAsync(Rich(Jpg))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await f.NewClient().SendAsync(Rich(Jpg))).StatusCode);
    }

    [Theory]
    [InlineData(false, false)]   // di default il video non produce nessun poster (niente volto in home)
    [InlineData(true, false)]    // con l'opzione attiva crea il fotogramma...
    [InlineData(true, true)]     // ...ma non sovrascrive una copertina già caricata
    public async Task La_conversione_non_sovrascrive_la_copertina_e_di_default_non_crea_fotogrammi(bool fotogramma, bool conCopertina)
    {
        using var f = Nuova();
        f.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<GECO.Corso.Infrastructure.CorsoOptions>>().Value.PosterDaVideo = fotogramma;
        Assert.True((await Svc(f).CreaLezioneAsync(await ModuloAsync(f, "2"), "Nuova", Piano.Base)).Ok);
        var l = await f.WithDbAsync((db, _) => db.Lezioni.AsNoTracking().SingleAsync(x => x.Cartella.StartsWith("l")));
        if (conCopertina) Assert.True((await Svc(f).SalvaCopertinaLezioneAsync(l.Id, "mia.jpg", new MemoryStream(Jpg))).Ok);

        var video = new MemoryStream(System.Text.Encoding.UTF8.GetBytes("VIDEO" + new string('x', 4096)));
        Assert.True((await f.Services.GetRequiredService<ConversioneService>().SalvaVideoAsync(l.Id, "v.mp4", video, 4101)).Ok);
        Assert.True(await f.Services.GetRequiredService<ConversioneService>().ProcessaProssimaAsync(CancellationToken.None));

        var poster = PosterPath(f, l.Cartella);
        if (conCopertina) Assert.Equal(Jpg, await File.ReadAllBytesAsync(poster));
        else Assert.Equal(fotogramma, File.Exists(poster));
    }

    [Fact]
    public async Task L_indirizzo_del_poster_cambia_quando_cambia_il_file_cosi_il_browser_non_tiene_la_copertina_vecchia()
    {
        using var f = Nuova();
        await f.CreaStudenteAsync("s@test.it", Piano.Base);
        await f.WithDbAsync(async (db, _) => { db.Lezioni.Single(l => l.Numero == "1.1").Pubblicata = true; await db.SaveChangesAsync(); return 0; });
        var id = await LezioneAsync(f, "1.1");
        using var c = await HttpHelpers.ClientLoggatoAsync(f, "s@test.it");

        await Svc(f).SalvaCopertinaLezioneAsync(id, "a.jpg", new MemoryStream(Jpg));
        File.SetLastWriteTimeUtc(PosterPath(f, "1.1"), new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var prima = System.Text.RegularExpressions.Regex.Match(await (await c.GetAsync("/modulo/1")).Content.ReadAsStringAsync(), @"/poster/1\.1\?v=[0-9a-f]+").Value;

        await Svc(f).SalvaCopertinaLezioneAsync(id, "b.jpg", new MemoryStream(Jpg.Concat(new byte[] { 1 }).ToArray()));
        File.SetLastWriteTimeUtc(PosterPath(f, "1.1"), new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc));
        var dopo = System.Text.RegularExpressions.Regex.Match(await (await c.GetAsync("/modulo/1")).Content.ReadAsStringAsync(), @"/poster/1\.1\?v=[0-9a-f]+").Value;

        Assert.NotEmpty(prima);
        Assert.NotEmpty(dopo);
        Assert.NotEqual(prima, dopo);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync(dopo)).StatusCode);        // il parametro non disturba il server
    }
}
