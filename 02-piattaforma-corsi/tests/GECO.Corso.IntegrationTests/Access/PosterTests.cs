using System.Net;
using GECO.Corso.Domain.Enums;
using GECO.Corso.IntegrationTests.Infrastructure;

namespace GECO.Corso.IntegrationTests.Access;

public class PosterTests : IClassFixture<PosterTests.Fixture>
{
    public class Fixture : IAsyncLifetime
    {
        public CorsoWebApplicationFactory F { get; } = new();

        public async Task InitializeAsync()
        {
            _ = F.NewClient();
            await F.PreparaLezioneAsync("0.1", true);                 // Base, pubblicata
            await F.PreparaLezioneAsync("3.1", true);                 // Avanzato
            await F.PreparaLezioneAsync("1.1", false);                // non pubblicata
            await F.CreaStudenteAsync("base@test.it", Piano.Base);
            await F.CreaStudenteAsync("admin@test.it", Piano.Pro, admin: true);
        }

        public Task DisposeAsync() { F.Dispose(); return Task.CompletedTask; }
    }

    private readonly Fixture _fx;
    public PosterTests(Fixture fx) => _fx = fx;

    [Fact]
    public async Task Anonimo_non_vede_i_poster()
    {
        var r = await _fx.F.NewClient().GetAsync("/poster/0.1");
        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        Assert.Null(r.Headers.Location);
    }

    [Fact]
    public async Task Lo_studente_vede_il_poster_di_una_lezione_accessibile_con_cache_privata()
    {
        using var c = await HttpHelpers.ClientLoggatoAsync(_fx.F, "base@test.it");
        var r = await c.GetAsync("/poster/0.1");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("image/jpeg", r.Content.Headers.ContentType!.MediaType);
        Assert.True(r.Headers.CacheControl!.Private);
    }

    [Theory]
    [InlineData("3.1")]   // piano superiore: niente immagine di una lezione bloccata
    [InlineData("1.1")]   // non pubblicata
    public async Task Niente_poster_per_lezioni_bloccate_o_non_pubblicate(string numero)
    {
        using var c = await HttpHelpers.ClientLoggatoAsync(_fx.F, "base@test.it");
        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync("/poster/" + numero)).StatusCode);
    }

    [Fact]
    public async Task L_admin_vede_anche_l_anteprima()
    {
        using var c = await HttpHelpers.ClientLoggatoAsync(_fx.F, "admin@test.it");
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/poster/1.1")).StatusCode);
    }

    [Theory]
    [InlineData("9.9")]            // lezione senza poster
    [InlineData("abc")]
    [InlineData("0.1.jpg")]
    [InlineData("..%2Fx")]
    public async Task Numeri_inesistenti_o_strani_sono_404_mai_file_fuori_cartella(string numero)
    {
        using var c = await HttpHelpers.ClientLoggatoAsync(_fx.F, "base@test.it");
        var r = await c.GetAsync("/poster/" + numero);
        Assert.True(r.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest, "ottenuto " + (int)r.StatusCode);
    }

    [Fact]
    public async Task Home_e_modulo_mostrano_i_poster_solo_delle_lezioni_accessibili()
    {
        using var c = await HttpHelpers.ClientLoggatoAsync(_fx.F, "base@test.it");
        var home = await (await c.GetAsync("/")).Content.ReadAsStringAsync();
        Assert.Contains("src=\"/poster/0.1?v=", home);

        var modulo3 = await (await c.GetAsync("/modulo/3")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("/poster/3.1", modulo3);       // bloccata: nessuna immagine

        var lezione = await (await c.GetAsync("/lezione/0.1")).Content.ReadAsStringAsync();
        Assert.Contains("poster=\"/poster/0.1?v=", lezione);  // il player parte con il fotogramma, non nero
    }
}
