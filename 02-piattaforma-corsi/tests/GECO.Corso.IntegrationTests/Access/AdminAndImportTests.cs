using System.Net;
using System.Text.Json;
using GECO.Corso.Domain.Entities;
using GECO.Corso.Domain.Enums;
using GECO.Corso.Infrastructure.Services;
using GECO.Corso.IntegrationTests.Infrastructure;
using GECO.Corso.Web.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GECO.Corso.IntegrationTests.Access;

public class AdminAccessTests : IClassFixture<AdminAccessTests.Fixture>
{
    public class Fixture : IAsyncLifetime
    {
        public CorsoWebApplicationFactory F { get; } = new();
        public async Task InitializeAsync()
        {
            _ = F.NewClient();
            await F.CreaStudenteAsync("base@test.it", Piano.Pro);   // anche un Pro NON è admin
            await F.CreaStudenteAsync("admin@test.it", Piano.Base, admin: true);
        }
        public Task DisposeAsync() { F.Dispose(); return Task.CompletedTask; }
    }

    private readonly Fixture _fx;
    public AdminAccessTests(Fixture fx) => _fx = fx;

    public static TheoryData<string> PagineAdmin => new()
    {
        "/admin", "/admin/studenti", "/admin/contenuti", "/admin/importa", "/admin/attivita",
    };

    [Theory]
    [MemberData(nameof(PagineAdmin))]
    public async Task Anonimo_va_al_login(string url)
    {
        var r = await _fx.F.NewClient().GetAsync(url);
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.Contains("/accedi", r.Headers.Location!.ToString());
    }

    [Theory]
    [MemberData(nameof(PagineAdmin))]
    public async Task Studente_anche_pro_non_entra(string url)
    {
        using var c = await HttpHelpers.ClientLoggatoAsync(_fx.F, "base@test.it");
        var r = await c.GetAsync(url);
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.Contains("/accesso-negato", r.Headers.Location!.ToString());
    }

    [Theory]
    [MemberData(nameof(PagineAdmin))]
    public async Task Admin_entra(string url)
    {
        using var c = await HttpHelpers.ClientLoggatoAsync(_fx.F, "admin@test.it");
        var r = await c.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
    }

    [Fact]
    public async Task Dettaglio_studente_e_riservato_all_admin()
    {
        var id = (await _fx.F.WithDbAsync((db, _) => db.Users.Where(u => u.Email == "base@test.it").Select(u => u.Id).SingleAsync()));
        using var stud = await HttpHelpers.ClientLoggatoAsync(_fx.F, "base@test.it");
        Assert.Equal(HttpStatusCode.Redirect, (await stud.GetAsync($"/admin/studenti/{id}")).StatusCode);
        using var adm = await HttpHelpers.ClientLoggatoAsync(_fx.F, "admin@test.it");
        Assert.Equal(HttpStatusCode.OK, (await adm.GetAsync($"/admin/studenti/{id}")).StatusCode);
    }
}

public class AdminServiceTests
{
    [Fact]
    public async Task Crea_studente_manda_invito_e_rifiuta_duplicati()
    {
        using var f = new CorsoWebApplicationFactory();
        _ = f.NewClient();
        var admin = f.Services.GetRequiredService<AdminService>();

        var (ok, err) = await admin.CreaStudenteAsync("nuovo@test.it", "Nuovo", Piano.Avanzato);
        Assert.NotNull(ok);
        Assert.Null(err);
        Assert.Single(f.Mail.Sent);

        var (dup, errDup) = await admin.CreaStudenteAsync("NUOVO@test.it", "Altro", Piano.Base);
        Assert.Null(dup);
        Assert.Contains("Esiste già", errDup);
        Assert.Single(f.Mail.Sent); // nessun secondo invito

        var (vuoto, errVuoto) = await admin.CreaStudenteAsync("", "", Piano.Base);
        Assert.Null(vuoto);
        Assert.NotNull(errVuoto);
    }

    [Fact]
    public async Task Cambio_piano_e_sospensione_hanno_effetto_immediato_sull_accesso()
    {
        using var f = new CorsoWebApplicationFactory();
        _ = f.NewClient();
        await f.PreparaLezioneAsync("3.1", true); // Avanzato
        var s = await f.CreaStudenteAsync("a@test.it", Piano.Base);
        var c = await HttpHelpers.ClientLoggatoAsync(f, "a@test.it");
        var admin = f.Services.GetRequiredService<AdminService>();

        Assert.Contains("data-lock", await (await c.GetAsync("/lezione/3.1")).Content.ReadAsStringAsync());

        Assert.Null(await admin.CambiaPianoAsync(s.Id, Piano.Avanzato));
        Assert.Contains("data-player", await (await c.GetAsync("/lezione/3.1")).Content.ReadAsStringAsync());

        Assert.Null(await admin.ImpostaStatoAsync(s.Id, StatoStudente.Sospeso));
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync("/lezione/3.1")).StatusCode);

        Assert.Null(await admin.ImpostaStatoAsync(s.Id, StatoStudente.Attivo));
        // dopo la riattivazione la sessione vecchia è stata invalidata dal cambio di stamp: serve un nuovo accesso
        f.Time.Advance(TimeSpan.FromMinutes(2));
        var c2 = await HttpHelpers.ClientLoggatoAsync(f, "a@test.it");
        Assert.Contains("data-player", await (await c2.GetAsync("/lezione/3.1")).Content.ReadAsStringAsync());

        var eventi = await f.WithDbAsync((db, _) => db.Eventi.Where(e => e.StudenteId == s.Id).Select(e => e.Tipo).ToListAsync());
        Assert.Contains(TipoEvento.PianoCambiato, eventi);
        Assert.Contains(TipoEvento.Sospeso, eventi);
        Assert.Contains(TipoEvento.Riattivato, eventi);
    }

    [Fact]
    public async Task Un_amministratore_non_si_sospende_da_qui()
    {
        using var f = new CorsoWebApplicationFactory();
        _ = f.NewClient();
        var a = await f.CreaStudenteAsync("admin@test.it", Piano.Pro, admin: true);
        var err = await f.Services.GetRequiredService<AdminService>().ImpostaStatoAsync(a.Id, StatoStudente.Sospeso);
        Assert.NotNull(err);
        Assert.Equal(StatoStudente.Attivo, (await f.WithDbAsync((db, _) => db.Users.AsNoTracking().SingleAsync(u => u.Id == a.Id))).Stato);
    }

    [Fact]
    public async Task Filtri_dell_elenco_studenti()
    {
        using var f = new CorsoWebApplicationFactory();
        _ = f.NewClient();
        await f.CreaStudenteAsync("mario@test.it", Piano.Base);
        await f.CreaStudenteAsync("luisa@test.it", Piano.Pro);
        await f.CreaStudenteAsync("sosp@test.it", Piano.Pro, StatoStudente.Sospeso);
        var admin = f.Services.GetRequiredService<AdminService>();

        Assert.Equal(3, (await admin.ListaStudentiAsync(null, null, null)).Count);
        Assert.Equal(2, (await admin.ListaStudentiAsync(Piano.Pro, null, null)).Count);
        Assert.Single(await admin.ListaStudentiAsync(null, StatoStudente.Sospeso, null));
        Assert.Single(await admin.ListaStudentiAsync(null, null, "MARIO"));
    }

    [Fact]
    public async Task Salva_lezione_cambia_titolo_piano_e_pubblicazione_e_rifiuta_titolo_vuoto()
    {
        using var f = new CorsoWebApplicationFactory();
        _ = f.NewClient();
        var admin = f.Services.GetRequiredService<AdminService>();
        var l = (await admin.ElencoLezioniAsync()).Single(x => x.Numero == "1.2");
        Assert.False(l.Pubblicata);

        Assert.Null(await admin.SalvaLezioneAsync(l.Id, "Prompt (nuovo titolo)", "desc", Piano.Avanzato, true));
        var dopo = (await admin.ElencoLezioniAsync()).Single(x => x.Numero == "1.2");
        Assert.Equal("Prompt (nuovo titolo)", dopo.Titolo);
        Assert.Equal(Piano.Avanzato, dopo.PianoMinimo);
        Assert.True(dopo.Pubblicata);
        Assert.NotNull(await admin.SalvaLezioneAsync(l.Id, "  ", null, Piano.Base, false));
    }

    [Fact]
    public async Task Attivita_individua_chi_e_fermo_da_7_giorni_e_gli_inviti_non_accettati()
    {
        using var f = new CorsoWebApplicationFactory();
        _ = f.NewClient();
        await f.CreaStudenteAsync("attivo@test.it", Piano.Base);
        await f.CreaStudenteAsync("fermo@test.it", Piano.Base);
        var admin = f.Services.GetRequiredService<AdminService>();

        var (inv, _) = await admin.CreaStudenteAsync("invitato@test.it", "Invitato", Piano.Base);
        Assert.NotNull(inv);

        Assert.Empty((await admin.AttivitaAsync()).Fermi);

        f.Time.Advance(TimeSpan.FromDays(8));
        await f.WithDbAsync(async (db, _) =>
        {
            var u = await db.Users.SingleAsync(x => x.Email == "attivo@test.it");
            u.UltimoAccesso = f.Time.GetUtcNow().UtcDateTime.AddDays(-1); // si è fatto vivo ieri
            await db.SaveChangesAsync();
        });
        var fermi = (await admin.AttivitaAsync()).Fermi.Select(x => x.Email).ToList();
        Assert.Contains("fermo@test.it", fermi);
        Assert.Contains("invitato@test.it", fermi);
        Assert.DoesNotContain("attivo@test.it", fermi);
        // il KPI conta solo chi ha già accettato l'invito: 'fermo' sì, 'invitato' no
        Assert.Equal(1, (await admin.KpiAsync()).Fermi7Giorni);
    }
}

public class ImportServiceTests
{
    private static void ScriviLezione(CorsoWebApplicationFactory f, string numero, string titolo, double durata, params (string file, byte[] dati, string? sha)[] allegati)
    {
        var dir = Path.Combine(f.VideoRoot, numero);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "master.m3u8"), "#EXTM3U\n");
        var m = new
        {
            numero,
            titoloCartella = titolo,
            durataSecondi = durata,
            hls = new { master = "master.m3u8", renditions = new[] { new { name = "720p", height = 720, bitrateKbps = 2500 } }, sottotitoli = "sottotitoli.vtt" },
            allegati = allegati.Select(a => new { file = a.file, nomeVisualizzato = Path.GetFileNameWithoutExtension(a.file), nomeDownload = a.file, size = (long)a.dati.Length, sha256 = a.sha }).ToArray(),
            generatoIl = "2026-11-19T10:00:00Z",
            toolVersion = "1.0.0",
        };
        File.WriteAllText(Path.Combine(dir, "manifest.json"), JsonSerializer.Serialize(m, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        foreach (var a in allegati)
        {
            Directory.CreateDirectory(Path.Combine(f.AllegatiRoot, numero));
            File.WriteAllBytes(Path.Combine(f.AllegatiRoot, numero, a.file), a.dati);
        }
    }

    private static Task<T> Svc<T>(CorsoWebApplicationFactory f, Func<ImportService, Task<T>> a)
        => f.WithDbAsync((db, sp) => a(sp.GetRequiredService<ImportService>()));

    [Fact]
    public async Task Lezione_esistente_diventa_aggiornata_poi_invariata_e_i_campi_admin_restano()
    {
        using var f = new CorsoWebApplicationFactory();
        _ = f.NewClient();
        ScriviLezione(f, "2.3", "Memoria dei sistemi agentici", 1235.4, ("appunti.pdf", [1, 2, 3], null));

        var scan = await Svc(f, s => s.ScanAsync());
        var riga = Assert.Single(scan);
        Assert.Equal(StatoImport.Aggiornata, riga.Stato);

        await f.WithDbAsync(async (db, _) =>
        {
            var l = await db.Lezioni.SingleAsync(x => x.Numero == "2.3");
            l.Titolo = "Titolo scelto da Alessandro";
            l.PianoMinimo = Piano.Pro;
            l.Pubblicata = true;
            l.Descrizione = "Descrizione mia";
            await db.SaveChangesAsync();
        });

        var applicate = await Svc(f, s => s.ApplyAsync(["2.3"]));
        Assert.Equal(StatoImport.Aggiornata, Assert.Single(applicate).Stato);

        var l = await f.WithDbAsync((db, _) => db.Lezioni.Include(x => x.Allegati).AsNoTracking().SingleAsync(x => x.Numero == "2.3"));
        Assert.Equal("Titolo scelto da Alessandro", l.Titolo);
        Assert.Equal(Piano.Pro, l.PianoMinimo);
        Assert.True(l.Pubblicata);
        Assert.Equal("Descrizione mia", l.Descrizione);
        Assert.Equal("2.3", l.CartellaHls);
        Assert.Equal("sottotitoli.vtt", l.FileSottotitoli);
        Assert.Equal(1236, l.DurataSecondi); // 1235.4 arrotondato per eccesso
        Assert.NotNull(l.ManifestHash);
        var all = Assert.Single(l.Allegati);
        Assert.Equal("2.3/appunti.pdf", all.PercorsoRelativo);
        Assert.Equal(3, all.DimensioneByte);

        Assert.Equal(StatoImport.Invariata, Assert.Single(await Svc(f, s => s.ScanAsync())).Stato);
    }

    [Fact]
    public async Task Lezione_sconosciuta_viene_creata_avanzato_non_pubblicata_e_segnalata()
    {
        using var f = new CorsoWebApplicationFactory();
        _ = f.NewClient();
        ScriviLezione(f, "5.9", "Lezione extra", 300);

        var riga = Assert.Single(await Svc(f, s => s.ScanAsync()));
        Assert.Equal(StatoImport.Nuova, riga.Stato);
        Assert.True(riga.PianoDaConfermare);

        await Svc(f, s => s.ApplyAsync(["5.9"]));
        var l = await f.WithDbAsync((db, _) => db.Lezioni.AsNoTracking().SingleAsync(x => x.Numero == "5.9"));
        Assert.Equal(Piano.Avanzato, l.PianoMinimo);
        Assert.False(l.Pubblicata);
        Assert.Equal("Lezione extra", l.Titolo);
    }

    [Fact]
    public async Task Allegato_tolto_dal_manifest_viene_rimosso_dal_database()
    {
        using var f = new CorsoWebApplicationFactory();
        _ = f.NewClient();
        ScriviLezione(f, "1.3", "Claude Code", 600, ("appunti.pdf", [1], null), ("progetto-calcolatrice.zip", [1, 2], null));
        await Svc(f, s => s.ApplyAsync(["1.3"]));
        Assert.Equal(2, await f.WithDbAsync((db, _) => db.Allegati.CountAsync()));

        ScriviLezione(f, "1.3", "Claude Code", 600, ("appunti.pdf", [1], null));
        await Svc(f, s => s.ApplyAsync(["1.3"]));
        var rimasti = await f.WithDbAsync((db, _) => db.Allegati.Select(a => a.PercorsoRelativo).ToListAsync());
        Assert.Equal(["1.3/appunti.pdf"], rimasti);
    }

    [Theory]
    [InlineData("allegato_mancante")]
    [InlineData("dimensione_diversa")]
    [InlineData("modulo_sconosciuto")]
    [InlineData("senza_master")]
    [InlineData("numero_diverso_dalla_cartella")]
    [InlineData("json_rotto")]
    public async Task Casi_di_errore_non_vengono_applicati(string caso)
    {
        using var f = new CorsoWebApplicationFactory();
        _ = f.NewClient();
        var numero = caso == "modulo_sconosciuto" ? "9.1" : "1.2";
        ScriviLezione(f, numero, "x", 100, ("appunti.pdf", [1, 2, 3], null));
        var dir = Path.Combine(f.VideoRoot, numero);
        switch (caso)
        {
            case "allegato_mancante": File.Delete(Path.Combine(f.AllegatiRoot, numero, "appunti.pdf")); break;
            case "dimensione_diversa": File.WriteAllBytes(Path.Combine(f.AllegatiRoot, numero, "appunti.pdf"), [1]); break;
            case "senza_master": File.Delete(Path.Combine(dir, "master.m3u8")); break;
            case "numero_diverso_dalla_cartella":
                File.WriteAllText(Path.Combine(dir, "manifest.json"), File.ReadAllText(Path.Combine(dir, "manifest.json")).Replace("\"numero\":\"1.2\"", "\"numero\":\"1.3\"")); break;
            case "json_rotto": File.WriteAllText(Path.Combine(dir, "manifest.json"), "{ non json"); break;
        }

        var riga = Assert.Single(await Svc(f, s => s.ScanAsync()));
        Assert.Equal(StatoImport.Errore, riga.Stato);

        var esito = await Svc(f, s => s.ApplyAsync([numero]));
        Assert.Equal(StatoImport.Errore, Assert.Single(esito).Stato);
        Assert.Null((await f.WithDbAsync((db, _) => db.Lezioni.AsNoTracking().SingleOrDefaultAsync(x => x.Numero == numero)))?.CartellaHls);
        Assert.Equal(0, await f.WithDbAsync((db, _) => db.Allegati.CountAsync()));
    }

    [Fact]
    public async Task Cartelle_di_lavoro_con_il_punto_davanti_sono_ignorate()
    {
        using var f = new CorsoWebApplicationFactory();
        _ = f.NewClient();
        Directory.CreateDirectory(Path.Combine(f.VideoRoot, ".incoming", "2.3"));
        Directory.CreateDirectory(Path.Combine(f.VideoRoot, ".old-2.3"));
        File.WriteAllText(Path.Combine(f.VideoRoot, ".old-2.3", "manifest.json"), "{}");
        Assert.Empty(await Svc(f, s => s.ScanAsync()));
    }

    [Fact]
    public async Task Import_applicato_scrive_un_evento()
    {
        using var f = new CorsoWebApplicationFactory();
        _ = f.NewClient();
        ScriviLezione(f, "2.3", "Memoria", 100);
        await Svc(f, s => s.ApplyAsync(["2.3"]));
        Assert.True(await f.WithDbAsync((db, _) => db.Eventi.AnyAsync(e => e.Tipo == TipoEvento.ImportApplicato)));
    }
}
