using System.Net;
using GECO.Corso.Domain.Enums;
using GECO.Corso.Infrastructure.Video;
using GECO.Corso.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GECO.Corso.IntegrationTests.Access;

/// <summary>
/// Regola di accesso su OGNI punto d'ingresso (pagina, video, segmento con Range, allegato, avanzamento) per ogni persona.
/// I codici attesi sono scritti a mano nelle InlineData, mai calcolati con AccessPolicy.
/// Lezioni: LB 0.1 (Base, pubblicata) · LA 3.1 (Avanzato, pubblicata) · LP 6.2 (Pro, pubblicata) · LU 1.1 (Base, NON pubblicata).
/// </summary>
public class AccessMatrixTests : IClassFixture<AccessMatrixTests.Fixture>
{
    public class Fixture : IAsyncLifetime
    {
        public CorsoWebApplicationFactory F { get; } = new();
        public Dictionary<string, Guid> Lezioni { get; } = new();
        public Dictionary<string, Guid> Allegati { get; } = new();
        public Dictionary<string, Guid> Utenti { get; } = new();

        public async Task InitializeAsync()
        {
            _ = F.NewClient(); // avvia l'host (migration + seed)
            Lezioni["LB"] = await F.PreparaLezioneAsync("0.1", true);
            Lezioni["LA"] = await F.PreparaLezioneAsync("3.1", true);
            Lezioni["LP"] = await F.PreparaLezioneAsync("6.2", true, Piano.Pro);
            Lezioni["LU"] = await F.PreparaLezioneAsync("1.1", false);
            foreach (var (k, id) in Lezioni)
                Allegati[k] = await F.WithDbAsync((db, _) => db.Allegati.Where(a => a.LezioneId == id).Select(a => a.Id).SingleAsync());

            Utenti["base"] = (await F.CreaStudenteAsync("base@test.it", Piano.Base)).Id;
            Utenti["avanzato"] = (await F.CreaStudenteAsync("avanzato@test.it", Piano.Avanzato)).Id;
            Utenti["pro"] = (await F.CreaStudenteAsync("pro@test.it", Piano.Pro)).Id;
            Utenti["sospeso"] = (await F.CreaStudenteAsync("sospeso@test.it", Piano.Avanzato)).Id;
            Utenti["admin"] = (await F.CreaStudenteAsync("admin@test.it", Piano.Pro, admin: true)).Id;
        }

        public Task DisposeAsync() { F.Dispose(); return Task.CompletedTask; }
    }

    private readonly Fixture _fx;
    public AccessMatrixTests(Fixture fx) => _fx = fx;

    private static string Numero(string chiave) => chiave switch { "LB" => "0.1", "LA" => "3.1", "LP" => "6.2", _ => "1.1" };

    private async Task<HttpClient?> ClientAsync(string persona)
    {
        if (persona == "anonimo") return _fx.F.NewClient();
        if (persona == "sospeso")
        {
            // Entra mentre è attivo, poi lo sospendiamo SENZA toccare il cookie: il server deve comunque negare.
            var c = await HttpHelpers.ClientLoggatoAsync(_fx.F, "avanzato@test.it");
            return c;
        }
        return await HttpHelpers.ClientLoggatoAsync(_fx.F, persona + "@test.it");
    }

    private async Task SospendiSeServeAsync(string persona)
    {
        if (persona != "sospeso") return;
        // Il sospeso è l'utente "avanzato" del client: usiamo un utente dedicato per non disturbare gli altri test.
        await _fx.F.WithDbAsync(async (db, _) =>
        {
            var u = await db.Users.SingleAsync(x => x.Email == "avanzato@test.it");
            u.Stato = StatoStudente.Sospeso;
            await db.SaveChangesAsync();
        });
        GECO.Corso.Web.Services.LessonAccessService.Invalida();
    }

    private async Task RiattivaAsync(string persona)
    {
        if (persona != "sospeso") return;
        await _fx.F.WithDbAsync(async (db, _) =>
        {
            var u = await db.Users.SingleAsync(x => x.Email == "avanzato@test.it");
            u.Stato = StatoStudente.Attivo;
            await db.SaveChangesAsync();
        });
        GECO.Corso.Web.Services.LessonAccessService.Invalida();
    }

    private Guid UserIdPer(string persona) => persona switch
    {
        "sospeso" => _fx.Utenti["avanzato"],
        "anonimo" => Guid.NewGuid(),
        _ => _fx.Utenti[persona],
    };

    // persona, lezione, pagina, marcatore atteso nel corpo ("" = nessuno)
    [Theory]
    [InlineData("anonimo", "LB", 302, "")]
    [InlineData("anonimo", "LA", 302, "")]
    [InlineData("base", "LB", 200, "data-player")]
    [InlineData("base", "LA", 200, "data-lock")]
    [InlineData("base", "LP", 200, "data-lock")]
    [InlineData("base", "LU", 404, "")]
    [InlineData("avanzato", "LB", 200, "data-player")]
    [InlineData("avanzato", "LA", 200, "data-player")]
    [InlineData("avanzato", "LP", 200, "data-lock")]
    [InlineData("avanzato", "LU", 404, "")]
    [InlineData("pro", "LB", 200, "data-player")]
    [InlineData("pro", "LA", 200, "data-player")]
    [InlineData("pro", "LP", 200, "data-player")]
    [InlineData("pro", "LU", 404, "")]
    [InlineData("sospeso", "LB", 404, "")]
    [InlineData("sospeso", "LA", 404, "")]
    [InlineData("admin", "LB", 200, "data-player")]
    [InlineData("admin", "LA", 200, "data-player")]
    [InlineData("admin", "LP", 200, "data-player")]
    [InlineData("admin", "LU", 200, "data-player")]
    public async Task Pagina_lezione(string persona, string lezione, int atteso, string marcatore)
    {
        using var c = await ClientAsync(persona);
        await SospendiSeServeAsync(persona);
        try
        {
            var r = await c!.GetAsync("/lezione/" + Numero(lezione));
            Assert.True(atteso == (int)r.StatusCode, $"atteso {atteso}, ottenuto {(int)r.StatusCode} Location={r.Headers.Location}");
            var corpo = await r.Content.ReadAsStringAsync();
            if (marcatore != "") Assert.Contains(marcatore, corpo);
            // Una lezione bloccata non deve mai contenere un token video.
            if (marcatore == "data-lock") Assert.DoesNotContain("/video/", corpo);
        }
        finally { await RiattivaAsync(persona); }
    }

    // persona, lezione, master.m3u8, segmento con Range, sottotitoli, allegato
    [Theory]
    [InlineData("anonimo", "LB", 401, 401, 401, 401)]
    [InlineData("base", "LB", 200, 206, 200, 200)]
    [InlineData("base", "LA", 403, 403, 403, 403)]
    [InlineData("base", "LP", 403, 403, 403, 403)]
    [InlineData("base", "LU", 403, 403, 403, 403)]
    [InlineData("avanzato", "LB", 200, 206, 200, 200)]
    [InlineData("avanzato", "LA", 200, 206, 200, 200)]
    [InlineData("avanzato", "LP", 403, 403, 403, 403)]
    [InlineData("avanzato", "LU", 403, 403, 403, 403)]
    [InlineData("pro", "LB", 200, 206, 200, 200)]
    [InlineData("pro", "LA", 200, 206, 200, 200)]
    [InlineData("pro", "LP", 200, 206, 200, 200)]
    [InlineData("pro", "LU", 403, 403, 403, 403)]
    [InlineData("sospeso", "LB", 403, 403, 403, 403)]
    [InlineData("sospeso", "LA", 403, 403, 403, 403)]
    [InlineData("admin", "LB", 200, 206, 200, 200)]
    [InlineData("admin", "LP", 200, 206, 200, 200)]
    [InlineData("admin", "LU", 200, 206, 200, 200)]
    public async Task Video_segmenti_sottotitoli_e_allegati(string persona, string lezione, int master, int segmento, int vtt, int allegato)
    {
        using var c = await ClientAsync(persona);
        await SospendiSeServeAsync(persona);
        try
        {
            var tokens = _fx.F.Services.GetRequiredService<VideoTokenService>();
            var token = tokens.Create(UserIdPer(persona), _fx.Lezioni[lezione]);

            Assert.Equal(master, (int)(await c!.GetAsync($"/video/{token}/master.m3u8")).StatusCode);

            var req = new HttpRequestMessage(HttpMethod.Get, $"/video/{token}/720p/seg_0000.ts");
            req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(0, 99);
            var rs = await c.SendAsync(req);
            Assert.Equal(segmento, (int)rs.StatusCode);
            if (segmento == 206) Assert.Equal(100, (await rs.Content.ReadAsByteArrayAsync()).Length);

            Assert.Equal(vtt, (int)(await c.GetAsync($"/video/{token}/sottotitoli.vtt")).StatusCode);
            Assert.Equal(allegato, (int)(await c.GetAsync($"/allegati/{_fx.Allegati[lezione]}")).StatusCode);
        }
        finally { await RiattivaAsync(persona); }
    }

    // persona, lezione, POST /api/avanzamento, POST /api/lezioni/{id}/completa
    [Theory]
    [InlineData("base", "LB", 204, 204)]
    [InlineData("base", "LA", 403, 403)]
    [InlineData("base", "LU", 403, 403)]
    [InlineData("avanzato", "LA", 204, 204)]
    [InlineData("avanzato", "LP", 403, 403)]
    [InlineData("pro", "LP", 204, 204)]
    [InlineData("pro", "LU", 403, 403)]
    [InlineData("sospeso", "LB", 403, 403)]
    [InlineData("admin", "LU", 204, 204)]
    public async Task Avanzamento(string persona, string lezione, int ping, int completa)
    {
        using var c = await ClientAsync(persona);
        var csrf = await HttpHelpers.CsrfAsync(c!);
        await SospendiSeServeAsync(persona);
        try
        {
            var id = _fx.Lezioni[lezione];
            var r1 = await c!.SendAsync(HttpHelpers.Json(HttpMethod.Post, "/api/avanzamento", new { lezioneId = id, posizione = 30 }, csrf));
            Assert.Equal(ping, (int)r1.StatusCode);
            var r2 = await c.SendAsync(HttpHelpers.Json(HttpMethod.Post, $"/api/lezioni/{id}/completa", null, csrf));
            Assert.Equal(completa, (int)r2.StatusCode);
        }
        finally { await RiattivaAsync(persona); }
    }

    [Fact]
    public async Task Anonimo_non_puo_registrare_avanzamento()
    {
        using var c = _fx.F.NewClient();
        var r = await c.PostAsJsonAsync("/api/avanzamento", new { lezioneId = _fx.Lezioni["LB"], posizione = 5 });
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }

    [Fact]
    public async Task Avanzamento_senza_token_antiforgery_e_rifiutato()
    {
        using var c = await ClientAsync("base");
        var r = await c!.PostAsJsonAsync("/api/avanzamento", new { lezioneId = _fx.Lezioni["LB"], posizione = 5 });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Admin_deve_essere_attivo_anche_per_l_anteprima()
    {
        using var c = await ClientAsync("admin");
        await _fx.F.WithDbAsync(async (db, _) =>
        {
            var u = await db.Users.SingleAsync(x => x.Email == "admin@test.it");
            u.Stato = StatoStudente.Sospeso;
            await db.SaveChangesAsync();
        });
        GECO.Corso.Web.Services.LessonAccessService.Invalida();
        try
        {
            var r = await c!.GetAsync("/lezione/1.1");
            Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        }
        finally
        {
            await _fx.F.WithDbAsync(async (db, _) =>
            {
                var u = await db.Users.SingleAsync(x => x.Email == "admin@test.it");
                u.Stato = StatoStudente.Attivo;
                await db.SaveChangesAsync();
            });
            GECO.Corso.Web.Services.LessonAccessService.Invalida();
        }
    }
}
