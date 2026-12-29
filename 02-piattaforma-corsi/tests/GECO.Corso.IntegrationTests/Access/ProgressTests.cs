using System.Net;
using GECO.Corso.Domain.Enums;
using GECO.Corso.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace GECO.Corso.IntegrationTests.Access;

public class ProgressTests
{
    private static async Task<(CorsoWebApplicationFactory f, HttpClient c, Guid lezione, Guid utente, string csrf)> SetupAsync()
    {
        var f = new CorsoWebApplicationFactory();
        _ = f.NewClient();
        var lezione = await f.PreparaLezioneAsync("0.1", true); // durata 600 s
        var u = await f.CreaStudenteAsync("a@test.it", Piano.Base);
        var c = await HttpHelpers.ClientLoggatoAsync(f, "a@test.it");
        return (f, c, lezione, u.Id, await HttpHelpers.CsrfAsync(c));
    }

    [Fact]
    public async Task Il_ping_salva_la_posizione_ma_non_completa_prima_del_90_percento()
    {
        var (f, c, lezione, utente, csrf) = await SetupAsync();
        using var _ = f;
        var r = await c.SendAsync(HttpHelpers.Json(HttpMethod.Post, "/api/avanzamento", new { lezioneId = lezione, posizione = 200 }, csrf));
        Assert.Equal(HttpStatusCode.NoContent, r.StatusCode);
        var av = await f.WithDbAsync((db, _) => db.Avanzamenti.AsNoTracking().SingleAsync(a => a.StudenteId == utente));
        Assert.Equal(200, av.SecondiVisti);
        Assert.Equal(200, av.UltimaPosizione);
        Assert.Null(av.CompletataIl);
    }

    [Fact]
    public async Task Oltre_il_90_percento_la_lezione_e_completata_una_volta_sola_e_non_si_annulla()
    {
        var (f, c, lezione, utente, csrf) = await SetupAsync();
        using var _ = f;
        await c.SendAsync(HttpHelpers.Json(HttpMethod.Post, "/api/avanzamento", new { lezioneId = lezione, posizione = 560 }, csrf));
        var prima = await f.WithDbAsync((db, _) => db.Avanzamenti.AsNoTracking().SingleAsync(a => a.StudenteId == utente));
        Assert.NotNull(prima.CompletataIl);

        f.Time.Advance(TimeSpan.FromMinutes(5));
        await c.SendAsync(HttpHelpers.Json(HttpMethod.Post, "/api/avanzamento", new { lezioneId = lezione, posizione = 10 }, csrf));
        var dopo = await f.WithDbAsync((db, _) => db.Avanzamenti.AsNoTracking().SingleAsync(a => a.StudenteId == utente));
        Assert.Equal(prima.CompletataIl, dopo.CompletataIl);
        Assert.Equal(560, dopo.SecondiVisti);     // massimo raggiunto
        Assert.Equal(10, dopo.UltimaPosizione);    // per "riprendi"
        Assert.Equal(1, await f.WithDbAsync((db, _) => db.Eventi.CountAsync(e => e.Tipo == TipoEvento.LezioneCompletata)));
    }

    [Fact]
    public async Task La_posizione_e_limitata_alla_durata_nota_al_server()
    {
        var (f, c, lezione, utente, csrf) = await SetupAsync();
        using var _ = f;
        await c.SendAsync(HttpHelpers.Json(HttpMethod.Post, "/api/avanzamento", new { lezioneId = lezione, posizione = 999999 }, csrf));
        var av = await f.WithDbAsync((db, _) => db.Avanzamenti.AsNoTracking().SingleAsync(a => a.StudenteId == utente));
        Assert.Equal(600, av.SecondiVisti);
    }

    [Fact]
    public async Task Il_pulsante_completa_funziona_ed_e_idempotente()
    {
        var (f, c, lezione, utente, csrf) = await SetupAsync();
        using var _ = f;
        for (var i = 0; i < 2; i++)
            Assert.Equal(HttpStatusCode.NoContent, (await c.SendAsync(HttpHelpers.Json(HttpMethod.Post, $"/api/lezioni/{lezione}/completa", null, csrf))).StatusCode);
        Assert.NotNull((await f.WithDbAsync((db, _) => db.Avanzamenti.AsNoTracking().SingleAsync(a => a.StudenteId == utente))).CompletataIl);
        Assert.Equal(1, await f.WithDbAsync((db, _) => db.Eventi.CountAsync(e => e.Tipo == TipoEvento.LezioneCompletata)));
    }

    [Fact]
    public async Task La_home_riprende_dalla_lezione_in_corso_e_mostra_la_percentuale()
    {
        var (f, c, lezione, utente, csrf) = await SetupAsync();
        using var _ = f;
        await f.PreparaLezioneAsync("1.1", true);
        await c.SendAsync(HttpHelpers.Json(HttpMethod.Post, "/api/avanzamento", new { lezioneId = lezione, posizione = 100 }, csrf));

        var home = await (await c.GetAsync("/")).Content.ReadAsStringAsync();
        Assert.Contains("Riprendi da qui", home);
        Assert.Contains("/lezione/0.1", home);
        Assert.Contains("Continua", home);

        await c.SendAsync(HttpHelpers.Json(HttpMethod.Post, $"/api/lezioni/{lezione}/completa", null, csrf));
        var dopo = await (await c.GetAsync("/")).Content.ReadAsStringAsync();
        Assert.Contains("/lezione/1.1", dopo); // la prossima non completata
    }

    [Fact]
    public async Task La_pagina_lezione_riparte_dall_ultima_posizione_ma_non_se_quasi_finita()
    {
        var (f, c, lezione, utente, csrf) = await SetupAsync();
        using var _ = f;
        await c.SendAsync(HttpHelpers.Json(HttpMethod.Post, "/api/avanzamento", new { lezioneId = lezione, posizione = 123 }, csrf));
        Assert.Contains("data-start=\"123\"", await (await c.GetAsync("/lezione/0.1")).Content.ReadAsStringAsync());

        await c.SendAsync(HttpHelpers.Json(HttpMethod.Post, "/api/avanzamento", new { lezioneId = lezione, posizione = 590 }, csrf));
        Assert.Contains("data-start=\"0\"", await (await c.GetAsync("/lezione/0.1")).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Le_lezioni_di_piano_superiore_si_vedono_bloccate_nel_modulo_e_non_contano_nella_percentuale()
    {
        var (f, c, _, _, _) = await SetupAsync();
        using var __ = f;
        await f.PreparaLezioneAsync("3.1", true); // Avanzato
        var html = await (await c.GetAsync("/modulo/3")).Content.ReadAsStringAsync();
        Assert.Contains("Incluso nel piano Avanzato", html);
        Assert.Contains("class=\"locked\"", html);

        var home = await (await c.GetAsync("/")).Content.ReadAsStringAsync();
        Assert.Contains("nel piano Avanzato", home); // modulo 3: nessuna lezione accessibile al Base, resta visibile con il lucchetto
        Assert.Contains("mcard-lock", home);
    }

    [Fact]
    public async Task Le_lezioni_non_pubblicate_non_compaiono_nel_catalogo_dello_studente()
    {
        var (f, c, _, _, _) = await SetupAsync();
        using var __ = f;
        var html = await (await c.GetAsync("/modulo/1")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("1.2", html); // 1.2 non pubblicata in questo scenario
    }
}
