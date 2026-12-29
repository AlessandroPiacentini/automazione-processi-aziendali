using System.Text.Json;
using GECO.Corso.Import;

namespace GECO.Corso.UnitTests.Import;

public class UploaderTests
{
    private const string Sha = "7e923d2129492b093fb5b069231f36e276ac284c0af4a94930a55a2c10a03d87";

    /// <summary>Costruisce a mano l'output di una lezione convertita (senza passare da ffmpeg).</summary>
    private static string MakeConverted(TempDir t, string number = "2.4", string seg = "ts-data")
    {
        var outDir = t.Dir("out");
        var lesson = t.Dir(@"out\" + number);
        File.WriteAllText(Path.Combine(lesson, "master.m3u8"), "#EXTM3U");
        File.WriteAllText(Path.Combine(lesson, "seg_0000.ts"), seg);
        var manifest = new LessonManifest(number, "Titolo", 10, new ManifestHls("master.m3u8", [], null),
            [new ManifestAttachment("appunti.pdf", "Appunti", "Appunti.pdf", 9, Sha)], "2026-11-19T10:00:00Z", "1.0.0");
        File.WriteAllText(Path.Combine(lesson, "manifest.json"), JsonSerializer.Serialize(manifest, JsonDefaults.Options));
        Converter.WriteSha256Sums(lesson);
        return outDir;
    }

    private static UploadOptions Opts(string outDir, string host = "corso@203.0.113.7", string remote = "/srv/corso", string? only = null, string? key = null) =>
        new(host, remote, outDir, LessonFolderParser.ParseOnly(only), 2222, key);

    [Fact]
    public async Task Sequenza_esatta_di_ssh_e_scp()
    {
        using var t = new TempDir();
        var outDir = MakeConverted(t);
        var runner = new FakeProcessRunner();

        var code = await new Uploader(runner, new StringWriter()).RunAsync(Opts(outDir, key: @"C:\k\id"));

        Assert.Equal(0, code);
        string[] common = ["-p", "2222", "-i", @"C:\k\id", "-o", "BatchMode=yes", "corso@203.0.113.7"];
        string[] scpCommon = ["-P", "2222", "-i", @"C:\k\id", "-o", "BatchMode=yes"];

        var calls = runner.Calls;
        Assert.Equal(7, calls.Count);

        void AssertSsh(int i, string cmd)
        {
            Assert.Equal("ssh", calls[i].FileName);
            Assert.Equal([.. common, cmd], calls[i].Args);
        }
        AssertSsh(0, "mkdir -p /srv/corso/video/.incoming /srv/corso/allegati/2.4");
        AssertSsh(1, "rm -rf /srv/corso/video/.incoming/2.4");
        Assert.Equal("scp", calls[2].FileName);
        Assert.Equal([.. scpCommon, "-r", "2.4", "corso@203.0.113.7:/srv/corso/video/.incoming/"], calls[2].Args);
        Assert.Equal(outDir, calls[2].WorkingDirectory); // sorgente relativa: niente "D:" scambiato per host
        AssertSsh(3, "cd /srv/corso/video/.incoming/2.4 && sha256sum -c --quiet SHA256SUMS");
        AssertSsh(4, "chmod -R a+rX /srv/corso/video/.incoming/2.4; cd /srv/corso/video && rm -rf .old-2.4; if [ -d 2.4 ]; then mv 2.4 .old-2.4; fi; mv .incoming/2.4 2.4 && rm -rf .old-2.4");
        Assert.Equal("scp", calls[5].FileName);
        Assert.Equal([.. scpCommon, "_allegati/2.4/appunti.pdf", "corso@203.0.113.7:/srv/corso/allegati/2.4/appunti.pdf"], calls[5].Args);
        AssertSsh(6, $"cd /srv/corso/allegati/2.4 && echo '{Sha}  appunti.pdf' | sha256sum -c --quiet && chmod a+r appunti.pdf");

        Assert.True(File.Exists(Path.Combine(outDir, ".upload-state.json")));
    }

    [Fact]
    public async Task Senza_chiave_niente_flag_i()
    {
        using var t = new TempDir();
        var outDir = MakeConverted(t);
        var runner = new FakeProcessRunner();
        await new Uploader(runner, new StringWriter()).RunAsync(Opts(outDir));
        Assert.DoesNotContain(runner.Calls, c => c.Args.Contains("-i"));
        Assert.All(runner.Calls, c => Assert.Contains("BatchMode=yes", c.Args));
    }

    [Fact]
    public async Task Verifica_remota_fallita_non_scrive_lo_stato_e_non_scambia()
    {
        using var t = new TempDir();
        var outDir = MakeConverted(t);
        var runner = new FakeProcessRunner
        {
            Handler = c => c.FileName == "ssh" && c.Args[^1].Contains("sha256sum -c --quiet SHA256SUMS")
                ? new ProcessResult(1, "", "FAILED")
                : new ProcessResult(0, "", "")
        };
        var log = new StringWriter();

        var code = await new Uploader(runner, log).RunAsync(Opts(outDir));

        Assert.Equal(1, code);
        Assert.False(File.Exists(Path.Combine(outDir, ".upload-state.json")));
        Assert.DoesNotContain(runner.Calls, c => c.Args.Any(a => a.Contains("mv .incoming/")));
        Assert.Contains("verifica sha256sum fallita", log.ToString());
    }

    [Fact]
    public async Task Allegato_non_verificato_non_finisce_nello_stato()
    {
        using var t = new TempDir();
        var outDir = MakeConverted(t);
        var runner = new FakeProcessRunner
        {
            Handler = c => c.FileName == "ssh" && c.Args[^1].Contains("echo '")
                ? new ProcessResult(1, "", "FAILED")
                : new ProcessResult(0, "", "")
        };
        Assert.Equal(1, await new Uploader(runner, new StringWriter()).RunAsync(Opts(outDir)));
        var state = Uploader.LoadState(outDir);
        Assert.Empty(state["2.4"].Attachments); // video verificato, allegato no
    }

    [Fact]
    public async Task Lezione_invariata_non_lancia_nulla()
    {
        using var t = new TempDir();
        var outDir = MakeConverted(t);
        await new Uploader(new FakeProcessRunner(), new StringWriter()).RunAsync(Opts(outDir));

        var runner2 = new FakeProcessRunner();
        var log = new StringWriter();
        Assert.Equal(0, await new Uploader(runner2, log).RunAsync(Opts(outDir)));
        Assert.Empty(runner2.Calls);
        Assert.Contains("saltata", log.ToString());
    }

    [Fact]
    public async Task Lezione_cambiata_ricarica_la_cartella_ma_non_l_allegato_uguale()
    {
        using var t = new TempDir();
        var outDir = MakeConverted(t);
        await new Uploader(new FakeProcessRunner(), new StringWriter()).RunAsync(Opts(outDir));

        MakeConverted(t, seg: "ts-data-nuovo");
        var runner = new FakeProcessRunner();
        Assert.Equal(0, await new Uploader(runner, new StringWriter()).RunAsync(Opts(outDir)));
        Assert.Contains(runner.Calls, c => c.FileName == "scp" && c.Args.Contains("-r"));
        Assert.DoesNotContain(runner.Calls, c => c.FileName == "scp" && c.Args.Any(a => a.Contains("appunti.pdf")));
    }

    [Fact]
    public async Task Filtro_only_carica_solo_le_lezioni_richieste()
    {
        using var t = new TempDir();
        var outDir = MakeConverted(t, "2.4");
        MakeConverted(t, "2.5");
        var runner = new FakeProcessRunner();
        await new Uploader(runner, new StringWriter()).RunAsync(Opts(outDir, only: "2.5"));
        Assert.All(runner.Calls.Where(c => c.FileName == "ssh"), c => Assert.DoesNotContain("2.4", c.Args[^1]));
        Assert.Contains(runner.Calls, c => c.Args[^1].Contains("2.5"));
    }

    [Theory]
    [InlineData("/srv/corso; rm -rf /")]
    [InlineData("/srv/corso/../etc")]
    [InlineData("srv/corso")]
    [InlineData("/srv/co rso")]
    [InlineData("/srv/$(id)")]
    [InlineData("/")]
    [InlineData("")]
    public async Task Percorso_remoto_non_valido_rifiutato_senza_lanciare_processi(string remote)
    {
        using var t = new TempDir();
        var outDir = MakeConverted(t);
        var runner = new FakeProcessRunner();
        await Assert.ThrowsAsync<ArgumentException>(() => new Uploader(runner, new StringWriter()).RunAsync(Opts(outDir, remote: remote)));
        Assert.Empty(runner.Calls);
    }

    [Theory]
    [InlineData("-oProxyCommand=evil")]
    [InlineData("user@host; ls")]
    [InlineData("a b@host")]
    public async Task Host_non_valido_rifiutato(string host)
    {
        using var t = new TempDir();
        var outDir = MakeConverted(t);
        var runner = new FakeProcessRunner();
        await Assert.ThrowsAsync<ArgumentException>(() => new Uploader(runner, new StringWriter()).RunAsync(Opts(outDir, host: host)));
        Assert.Empty(runner.Calls);
    }

    [Theory]
    [InlineData("2.4;rm")]
    [InlineData("../x")]
    [InlineData("a b")]
    [InlineData("..")]
    [InlineData("-rf")]
    [InlineData("")]
    public void Token_lezione_non_valido(string token) =>
        Assert.Throws<ArgumentException>(() => Uploader.ValidateToken(token, "Numero lezione"));

    [Fact]
    public void Percorso_remoto_valido_senza_slash_finale()
    {
        Assert.Equal("/srv/corso", Uploader.ValidateRemoteRoot("/srv/corso/"));
        Assert.Equal("/srv/corso-1_x.y", Uploader.ValidateRemoteRoot("/srv/corso-1_x.y"));
    }

    [Fact]
    public void Status_riporta_convertite_e_caricate()
    {
        using var t = new TempDir();
        t.Touch(@"src\Modulo 2 - Agenti\2.4 - Da chat\2.4 - Da chat.mp4");
        t.Touch(@"src\Modulo 2 - Agenti\2.5 - Altra\2.5 - Altra.mp4");
        MakeConverted(t, "2.4");
        var lines = StatusCommand.Build(t.Combine("src"), t.Combine("out"));
        var row24 = lines.Single(l => l.StartsWith("2.4"));
        Assert.Contains("si (stato assente)", row24);
        var row25 = lines.Single(l => l.StartsWith("2.5"));
        Assert.Matches(@"no\s+no$", row25);
        Assert.Contains("Lezioni: 2", lines[^1]);
    }
}
