using System.Net;
using System.Text;
using GECO.Corso.Domain.Enums;
using GECO.Corso.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace GECO.Corso.IntegrationTests.Content;

/// <summary>Gli endpoint di caricamento: solo admin, con l'intestazione anti-CSRF, in streaming.</summary>
public class ContenutiEndpointTests : IClassFixture<ContenutiEndpointTests.Fixture>
{
    public class Fixture : IAsyncLifetime
    {
        public CorsoWebApplicationFactory F { get; } = new();
        public Guid Lezione { get; private set; }

        public async Task InitializeAsync()
        {
            _ = F.NewClient();
            await F.CreaStudenteAsync("admin@test.it", Piano.Pro, admin: true);
            await F.CreaStudenteAsync("studente@test.it", Piano.Pro);
            Lezione = await F.WithDbAsync((db, _) => db.Lezioni.Where(l => l.Numero == "1.3").Select(l => l.Id).SingleAsync());
        }

        public Task DisposeAsync() { F.Dispose(); return Task.CompletedTask; }
    }

    private readonly Fixture _fx;
    public ContenutiEndpointTests(Fixture fx) => _fx = fx;

    private static HttpRequestMessage Post(string url, byte[] corpo, string nome, bool intestazione = true)
    {
        var r = new HttpRequestMessage(HttpMethod.Post, url) { Content = new ByteArrayContent(corpo) };
        if (intestazione) r.Headers.Add("X-Corso-Upload", "1");
        r.Headers.Add("X-File-Name", Uri.EscapeDataString(nome));
        return r;
    }

    private string Url(string tipo) => $"/admin/api/lezioni/{_fx.Lezione}/{tipo}";

    [Theory]
    [InlineData("video")]
    [InlineData("sottotitoli")]
    [InlineData("allegati")]
    public async Task Anonimo_e_studente_non_possono_caricare_nulla(string tipo)
    {
        var anonimo = await _fx.F.NewClient().SendAsync(Post(Url(tipo), [1, 2, 3], "a.mp4"));
        Assert.Equal(HttpStatusCode.Unauthorized, anonimo.StatusCode);

        using var s = await HttpHelpers.ClientLoggatoAsync(_fx.F, "studente@test.it");
        var studente = await s.SendAsync(Post(Url(tipo), [1, 2, 3], "a.mp4"));
        Assert.Equal(HttpStatusCode.Forbidden, studente.StatusCode);
        Assert.Equal(0, await _fx.F.WithDbAsync((db, _) => db.Allegati.CountAsync(a => a.LezioneId == _fx.Lezione)));
    }

    [Theory]
    [InlineData("video")]
    [InlineData("sottotitoli")]
    [InlineData("allegati")]
    public async Task Senza_l_intestazione_anti_csrf_anche_l_admin_viene_rifiutato(string tipo)
    {
        using var a = await HttpHelpers.ClientLoggatoAsync(_fx.F, "admin@test.it");
        var r = await a.SendAsync(Post(Url(tipo), [1, 2, 3], "a.pdf", intestazione: false));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task L_admin_carica_un_allegato_e_lo_ritrova_scaricabile_da_chi_puo_vedere_la_lezione()
    {
        using var a = await HttpHelpers.ClientLoggatoAsync(_fx.F, "admin@test.it");
        var r = await a.SendAsync(Post(Url("allegati"), new byte[3000], "Esercizi È.pdf"));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var riga = await _fx.F.WithDbAsync((db, _) => db.Allegati.AsNoTracking().SingleAsync(x => x.LezioneId == _fx.Lezione));
        Assert.Equal("Esercizi È.pdf", riga.NomeFileDownload);
        Assert.Equal(3000, riga.DimensioneByte);
        Assert.Equal(HttpStatusCode.OK, (await a.GetAsync($"/allegati/{riga.Id}")).StatusCode); // l'admin vede anche le lezioni non pubblicate
    }

    [Fact]
    public async Task Allegato_non_ammesso_e_vuoto_danno_errore_leggibile()
    {
        using var a = await HttpHelpers.ClientLoggatoAsync(_fx.F, "admin@test.it");
        var exe = await a.SendAsync(Post(Url("allegati"), [1, 2, 3], "programma.exe"));
        Assert.Equal(HttpStatusCode.BadRequest, exe.StatusCode);
        Assert.Contains("non ammesso", await exe.Content.ReadAsStringAsync());
        var vuoto = await a.SendAsync(Post(Url("allegati"), [], "vuoto.pdf"));
        Assert.Equal(HttpStatusCode.BadRequest, vuoto.StatusCode);
    }

    [Fact]
    public async Task L_admin_carica_un_video_che_va_in_coda_e_un_file_non_video_viene_rifiutato()
    {
        using var a = await HttpHelpers.ClientLoggatoAsync(_fx.F, "admin@test.it");
        var lez = await _fx.F.WithDbAsync((db, _) => db.Lezioni.Where(l => l.Numero == "1.4").Select(l => l.Id).SingleAsync());

        var no = await a.SendAsync(Post($"/admin/api/lezioni/{lez}/video", Encoding.UTF8.GetBytes("non è un video"), "x.mp4"));
        Assert.Equal(HttpStatusCode.BadRequest, no.StatusCode);
        Assert.Contains("video", await no.Content.ReadAsStringAsync());

        var ok = await a.SendAsync(Post($"/admin/api/lezioni/{lez}/video", Encoding.UTF8.GetBytes("VIDEO" + new string('x', 5000)), "lezione.mp4"));
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var job = await _fx.F.WithDbAsync((db, _) => db.Lavorazioni.AsNoTracking().SingleAsync(j => j.LezioneId == lez));
        Assert.Equal(GECO.Corso.Domain.Entities.StatoLavorazione.InCoda, job.Stato);
    }

    [Fact]
    public async Task Sottotitoli_srt_si_caricano_via_http()
    {
        using var a = await HttpHelpers.ClientLoggatoAsync(_fx.F, "admin@test.it");
        var lez = await _fx.F.WithDbAsync((db, _) => db.Lezioni.Where(l => l.Numero == "1.5").Select(l => l.Id).SingleAsync());
        var r = await a.SendAsync(Post($"/admin/api/lezioni/{lez}/sottotitoli", Encoding.UTF8.GetBytes("1\n00:00:01,000 --> 00:00:02,000\nCiao\n"), "s.srt"));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var male = await a.SendAsync(Post($"/admin/api/lezioni/{lez}/sottotitoli", Encoding.UTF8.GetBytes("testo qualsiasi"), "s.srt"));
        Assert.Equal(HttpStatusCode.BadRequest, male.StatusCode);
    }

    [Fact]
    public async Task Lezione_inesistente_da_404_o_errore_mai_un_file_a_caso()
    {
        using var a = await HttpHelpers.ClientLoggatoAsync(_fx.F, "admin@test.it");
        var r = await a.SendAsync(Post($"/admin/api/lezioni/{Guid.NewGuid()}/allegati", [1], "a.pdf"));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("non trovata", await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task La_pagina_contenuti_e_riservata_all_admin()
    {
        Assert.Equal(HttpStatusCode.Redirect, (await _fx.F.NewClient().GetAsync("/admin/contenuti")).StatusCode);
        using var s = await HttpHelpers.ClientLoggatoAsync(_fx.F, "studente@test.it");
        Assert.Contains("/accesso-negato", (await s.GetAsync("/admin/contenuti")).Headers.Location!.ToString());
        using var a = await HttpHelpers.ClientLoggatoAsync(_fx.F, "admin@test.it");
        var html = await (await a.GetAsync("/admin/contenuti")).Content.ReadAsStringAsync();
        Assert.Contains("Nuovo modulo", html);
        Assert.Contains("Introduzione", html);
    }
}
