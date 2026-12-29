using GECO.Corso.Infrastructure;
using GECO.Corso.Infrastructure.Services;
using GECO.Corso.Infrastructure.Video;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace GECO.Corso.UnitTests;

public class VideoTokenServiceTests
{
    private const string Key = "chiave-di-test-lunga-almeno-32-caratteri-0123456789";
    private static readonly Guid U = Guid.NewGuid();
    private static readonly Guid L = Guid.NewGuid();

    private static VideoTokenService Svc(FakeTimeProvider t, string key = Key, TimeSpan? vita = null)
        => new(Options.Create(new VideoTokenOptions { Key = key, Lifetime = vita ?? TimeSpan.FromHours(5) }), t);

    [Fact]
    public void Round_trip()
    {
        var t = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var s = Svc(t);
        Assert.True(s.TryValidate(s.Create(U, L), out var d));
        Assert.Equal(U, d.StudenteId);
        Assert.Equal(L, d.LezioneId);
    }

    [Fact]
    public void Scade_dopo_la_durata()
    {
        var t = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var s = Svc(t);
        var token = s.Create(U, L);
        t.Advance(TimeSpan.FromHours(4.9));
        Assert.True(s.TryValidate(token, out _));
        t.Advance(TimeSpan.FromHours(0.2));
        Assert.False(s.TryValidate(token, out _));
    }

    [Fact]
    public void Firma_manomessa_o_payload_manomesso_sono_rifiutati()
    {
        var t = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var s = Svc(t);
        var token = s.Create(U, L);
        var parti = token.Split('.');

        var firmaCambiata = parti[0] + "." + (parti[1][0] == 'A' ? "B" : "A") + parti[1][1..];
        Assert.False(s.TryValidate(firmaCambiata, out _));

        var altro = s.Create(Guid.NewGuid(), L).Split('.')[0];
        Assert.False(s.TryValidate(altro + "." + parti[1], out _));
    }

    [Fact]
    public void Chiave_diversa_non_valida()
    {
        var t = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var token = Svc(t).Create(U, L);
        Assert.False(Svc(t, "un-altra-chiave-lunga-almeno-32-caratteri-9876543210").TryValidate(token, out _));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("a.b.c")]
    [InlineData("%%%.%%%")]
    [InlineData("..")]
    public void Input_malformato_e_rifiutato_senza_eccezioni(string? token)
        => Assert.False(Svc(new FakeTimeProvider(DateTimeOffset.UtcNow)).TryValidate(token, out _));

    [Fact]
    public void Token_troppo_lungo_e_rifiutato()
        => Assert.False(Svc(new FakeTimeProvider(DateTimeOffset.UtcNow)).TryValidate(new string('a', 5000), out _));

    [Fact]
    public void Chiave_corta_impedisce_l_avvio()
        => Assert.Throws<InvalidOperationException>(() => Svc(new FakeTimeProvider(DateTimeOffset.UtcNow), "corta"));
}

public class VideoPathGuardTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "guard-" + Guid.NewGuid().ToString("N"));

    public VideoPathGuardTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "2.3", "720p"));
        Directory.CreateDirectory(Path.Combine(_root, "altra"));
    }

    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    [Theory]
    [InlineData("master.m3u8")]
    [InlineData("720p/index.m3u8")]
    [InlineData("720p/seg_0001.ts")]
    [InlineData("sottotitoli.vtt")]
    public void File_ammessi_si_risolvono_dentro_la_cartella(string file)
    {
        var p = VideoPathGuard.RisolviVideo(_root, "2.3", file);
        Assert.NotNull(p);
        Assert.StartsWith(Path.GetFullPath(Path.Combine(_root, "2.3")), p);
    }

    [Theory]
    [InlineData("../altra/master.m3u8")]
    [InlineData("..%2Faltra/master.m3u8")]
    [InlineData("%2e%2e/altra/master.m3u8")]
    [InlineData("720p/../../altra/master.m3u8")]
    [InlineData("..\\altra\\master.m3u8")]
    [InlineData("720p\\seg_0001.ts")]
    [InlineData("/etc/passwd")]
    [InlineData("C:\\Windows\\win.ini")]
    [InlineData("manifest.json")]
    [InlineData("SHA256SUMS")]
    [InlineData("master.m3u8.bak")]
    [InlineData("master.mp4")]
    [InlineData("a/b/c/master.m3u8")]
    [InlineData("")]
    [InlineData(null)]
    public void File_non_ammessi_o_fuori_cartella_sono_rifiutati(string? file)
        => Assert.Null(VideoPathGuard.RisolviVideo(_root, "2.3", file));

    [Theory]
    [InlineData("..")]
    [InlineData("../altra")]
    [InlineData("2.3/../altra")]
    [InlineData("/2.3")]
    [InlineData("")]
    [InlineData(null)]
    public void Cartella_hls_pericolosa_e_rifiutata(string? cartella)
        => Assert.Null(VideoPathGuard.RisolviVideo(_root, cartella, "master.m3u8"));

    [Theory]
    [InlineData("1.3/appunti.pdf", true)]
    [InlineData("1.3/progetto-calcolatrice.zip", true)]
    [InlineData("../video/2.3/master.m3u8", false)]
    [InlineData("1.3\\appunti.pdf", false)]
    [InlineData("/etc/passwd", false)]
    [InlineData("", false)]
    public void Allegati(string percorso, bool atteso)
        => Assert.Equal(atteso, VideoPathGuard.RisolviAllegato(_root, percorso) is not null);
}

public class ProgressRulesTests
{
    [Theory]
    [InlineData(0, 30, 600, 30)]
    [InlineData(100, 30, 600, 100)]     // non torna indietro: massimo raggiunto
    [InlineData(100, 9999, 600, 600)]   // limitato alla durata del server
    [InlineData(0, -5, 600, 0)]
    [InlineData(50, 70, null, 70)]      // durata ignota: nessun limite
    public void SecondiVisti_massimo_monotono_e_limitato(int prima, int pos, int? durata, int atteso)
        => Assert.Equal(atteso, ProgressRules.SecondiVisti(prima, pos, durata));

    [Theory]
    [InlineData(539, 600, false)]
    [InlineData(540, 600, true)]   // 90% esatto
    [InlineData(600, 600, true)]
    [InlineData(10, null, false)]
    [InlineData(10, 0, false)]
    public void Completata_da_90_percento(int visti, int? durata, bool atteso)
        => Assert.Equal(atteso, ProgressRules.Completata(visti, durata));
}


public class PosterGuardTests
{
    [Theory]
    [InlineData("2.3")]
    [InlineData("P.1")]
    [InlineData("0.1")]
    [InlineData("l8f3a9c1d2e")]   // cartella di una lezione creata dal pannello
    public void Numeri_validi_puntano_a_VideoRoot_poster(string numero)
    {
        var root = Path.Combine(Path.GetTempPath(), "radice-video");
        var p = VideoPathGuard.RisolviPoster(root, numero);
        Assert.NotNull(p);
        Assert.StartsWith(Path.GetFullPath(Path.Combine(root, "_poster")), p);
        Assert.EndsWith(numero + ".jpg", p);
    }

    [Theory]
    [InlineData("..")]
    [InlineData("../x")]
    [InlineData("2.3/../../x")]
    [InlineData("a/b")]
    [InlineData("a\b")]
    [InlineData(".nascosta")]
    [InlineData("con spazio")]
    [InlineData("")]
    [InlineData(null)]
    public void Numeri_non_validi_sono_rifiutati(string? numero)
        => Assert.Null(VideoPathGuard.RisolviPoster(Path.GetTempPath(), numero));
}
