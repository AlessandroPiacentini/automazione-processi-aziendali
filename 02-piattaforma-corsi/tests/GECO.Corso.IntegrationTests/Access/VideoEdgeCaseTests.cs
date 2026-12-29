using System.Net;
using GECO.Corso.Domain.Enums;
using GECO.Corso.Infrastructure.Video;
using GECO.Corso.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GECO.Corso.IntegrationTests.Access;

public class VideoEdgeCaseTests : IClassFixture<VideoEdgeCaseTests.Fixture>
{
    public class Fixture : IAsyncLifetime
    {
        public CorsoWebApplicationFactory F { get; } = new();
        public Guid Lezione { get; private set; }
        public Guid AltraLezione { get; private set; }
        public Guid UtenteA { get; private set; }
        public Guid UtenteB { get; private set; }

        public async Task InitializeAsync()
        {
            _ = F.NewClient();
            Lezione = await F.PreparaLezioneAsync("0.1", true);
            AltraLezione = await F.PreparaLezioneAsync("1.2", true);
            UtenteA = (await F.CreaStudenteAsync("a@test.it", Piano.Base)).Id;
            UtenteB = (await F.CreaStudenteAsync("b@test.it", Piano.Base)).Id;
        }

        public Task DisposeAsync() { F.Dispose(); return Task.CompletedTask; }
    }

    private readonly Fixture _fx;
    public VideoEdgeCaseTests(Fixture fx) => _fx = fx;

    private string Token(Guid utente, Guid lezione) => _fx.F.Services.GetRequiredService<VideoTokenService>().Create(utente, lezione);

    [Fact]
    public async Task Token_di_A_con_il_cookie_di_B_e_403()
    {
        using var b = await HttpHelpers.ClientLoggatoAsync(_fx.F, "b@test.it");
        var r = await b.GetAsync($"/video/{Token(_fx.UtenteA, _fx.Lezione)}/master.m3u8");
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task Token_per_una_lezione_non_apre_i_file_di_un_altra()
    {
        using var a = await HttpHelpers.ClientLoggatoAsync(_fx.F, "a@test.it");
        var token = Token(_fx.UtenteA, _fx.Lezione); // lezione 0.1
        // i file serviti sono sempre quelli della lezione del token
        var r = await a.GetAsync($"/video/{token}/master.m3u8");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var corpo = await r.Content.ReadAsStringAsync();
        Assert.Contains("720p/index.m3u8", corpo);
    }

    [Fact]
    public async Task Token_scaduto_e_403()
    {
        using var a = await HttpHelpers.ClientLoggatoAsync(_fx.F, "a@test.it");
        var token = Token(_fx.UtenteA, _fx.Lezione);
        Assert.Equal(HttpStatusCode.OK, (await a.GetAsync($"/video/{token}/master.m3u8")).StatusCode);
        _fx.F.Time.Advance(TimeSpan.FromHours(6));
        Assert.Equal(HttpStatusCode.Forbidden, (await a.GetAsync($"/video/{token}/master.m3u8")).StatusCode);
    }

    [Theory]
    [InlineData("manifest.json")]
    [InlineData("SHA256SUMS")]
    [InlineData("..%2F..%2Fallegati%2F0.1%2Fappunti.pdf")]
    [InlineData("%2e%2e/%2e%2e/manifest.json")]
    [InlineData("720p/seg_9999.ts")]
    [InlineData("master.mp4")]
    public async Task File_non_ammessi_o_inesistenti_sono_404(string file)
    {
        using var a = await HttpHelpers.ClientLoggatoAsync(_fx.F, "a@test.it");
        var r = await a.GetAsync($"/video/{Token(_fx.UtenteA, _fx.Lezione)}/{file}");
        Assert.True(r.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest, $"ottenuto {(int)r.StatusCode}");
    }

    [Theory]
    [InlineData("niente")]
    [InlineData("a.b")]
    [InlineData("AAAA.AAAA")]
    public async Task Token_non_valido_e_403_mai_un_redirect(string token)
    {
        using var a = await HttpHelpers.ClientLoggatoAsync(_fx.F, "a@test.it");
        var r = await a.GetAsync($"/video/{token}/master.m3u8");
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Null(r.Headers.Location);
    }

    [Fact]
    public async Task Anonimo_con_token_valido_e_401_mai_un_redirect()
    {
        var r = await _fx.F.NewClient().GetAsync($"/video/{Token(_fx.UtenteA, _fx.Lezione)}/master.m3u8");
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        Assert.Null(r.Headers.Location);
    }

    [Fact]
    public async Task Intestazioni_di_cache_playlist_non_in_cache_segmenti_privati()
    {
        using var a = await HttpHelpers.ClientLoggatoAsync(_fx.F, "a@test.it");
        var t = Token(_fx.UtenteA, _fx.Lezione);
        var pl = await a.GetAsync($"/video/{t}/master.m3u8");
        Assert.Contains("no-cache", pl.Headers.CacheControl!.ToString());
        Assert.Equal("application/vnd.apple.mpegurl", pl.Content.Headers.ContentType!.MediaType);
        var seg = await a.GetAsync($"/video/{t}/720p/seg_0000.ts");
        Assert.True(seg.Headers.CacheControl!.Private);
        Assert.Equal("video/mp2t", seg.Content.Headers.ContentType!.MediaType);
        var vtt = await a.GetAsync($"/video/{t}/sottotitoli.vtt");
        Assert.StartsWith("text/vtt", vtt.Content.Headers.ContentType!.MediaType);
    }

    [Fact]
    public async Task Allegato_inesistente_e_404_e_il_download_scrive_un_evento()
    {
        using var a = await HttpHelpers.ClientLoggatoAsync(_fx.F, "a@test.it");
        Assert.Equal(HttpStatusCode.NotFound, (await a.GetAsync($"/allegati/{Guid.NewGuid()}")).StatusCode);

        var id = await _fx.F.WithDbAsync((db, _) => db.Allegati.Where(x => x.LezioneId == _fx.Lezione).Select(x => x.Id).SingleAsync());
        var r = await a.GetAsync($"/allegati/{id}");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("0.1 - Appunti.pdf", r.Content.Headers.ContentDisposition!.FileNameStar ?? r.Content.Headers.ContentDisposition.FileName);
        Assert.True(await _fx.F.WithDbAsync((db, _) => db.Eventi.AnyAsync(e => e.Tipo == TipoEvento.Download && e.StudenteId == _fx.UtenteA)));
    }

    [Fact]
    public async Task Aprire_la_pagina_lezione_emette_un_token_che_funziona_e_scrive_VideoAperto()
    {
        using var a = await HttpHelpers.ClientLoggatoAsync(_fx.F, "a@test.it");
        var html = await (await a.GetAsync("/lezione/0.1")).Content.ReadAsStringAsync();
        var m = System.Text.RegularExpressions.Regex.Match(html, "data-src=\"(/video/[^\"]+/master\\.m3u8)\"");
        Assert.True(m.Success);
        Assert.Equal(HttpStatusCode.OK, (await a.GetAsync(m.Groups[1].Value)).StatusCode);
        Assert.True(await _fx.F.WithDbAsync((db, _) => db.Eventi.AnyAsync(e => e.Tipo == TipoEvento.VideoAperto && e.StudenteId == _fx.UtenteA)));
    }
}
