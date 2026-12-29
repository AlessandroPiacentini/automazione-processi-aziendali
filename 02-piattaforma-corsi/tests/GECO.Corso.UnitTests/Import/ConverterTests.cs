using System.Text.Json;
using GECO.Corso.Import;

namespace GECO.Corso.UnitTests.Import;

public class ConverterTests
{
    private const string ProbeJson = """
        {"streams":[{"codec_type":"video","width":1920,"height":1080,"r_frame_rate":"30/1","avg_frame_rate":"30/1"},
                    {"codec_type":"audio"}],
         "format":{"duration":"573.800000"}}
        """;

    /// <summary>Runner che simula ffprobe e ffmpeg (crea i file di output nella cwd).</summary>
    private static FakeProcessRunner NewRunner(Func<RecordedCall, ProcessResult?>? ffmpegOverride = null)
    {
        var r = new FakeProcessRunner();
        r.Handler = call =>
        {
            if (call.FileName == "ffprobe") return new ProcessResult(0, ProbeJson, "");
            var over = ffmpegOverride?.Invoke(call);
            if (over is not null) return over;
            if (call.Args.Contains("lavfi")) return new ProcessResult(0, "", ""); // test nvenc
            // ffmpeg "vero": un master e un segmento per ogni qualità
            var cwd = call.WorkingDirectory!;
            File.WriteAllText(Path.Combine(cwd, "master.m3u8"), "#EXTM3U");
            foreach (var d in Directory.GetDirectories(cwd))
            {
                File.WriteAllText(Path.Combine(d, "index.m3u8"), "#EXTM3U " + Path.GetFileName(d));
                File.WriteAllText(Path.Combine(d, "seg_0000.ts"), "ts " + Path.GetFileName(d));
            }
            return new ProcessResult(0, "", "");
        };
        return r;
    }

    private static Converter NewConverter(FakeProcessRunner runner, StringWriter log) =>
        new(runner, "ffmpeg", "ffprobe", log, new FixedTime(new DateTimeOffset(2026, 11, 19, 10, 0, 0, TimeSpan.Zero)));

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static string BuildSource(TempDir t)
    {
        t.Touch(@"src\Modulo 2 - Agenti\2.4 - Da chat\2.4 - Da chat.mp4", "fake-video");
        t.Touch(@"src\Modulo 2 - Agenti\2.4 - Da chat\2.4 - Da chat.srt", "1\n00:00:01,000 --> 00:00:02,000\nCiao\n");
        t.Touch(@"src\Modulo 2 - Agenti\2.4 - Da chat\2.4 - Appunti.pdf", "pdf-bytes");
        return t.Combine("src");
    }

    private static ConvertOptions Opts(TempDir t, string? only = null, string encoder = "x264", bool dry = false) =>
        new(t.Combine("src"), t.Combine("out"), LessonFolderParser.ParseOnly(only), encoder, dry);

    [Fact]
    public async Task Converte_lezione_scrive_output_manifest_sums_e_stato()
    {
        using var t = new TempDir();
        BuildSource(t);
        var runner = NewRunner();
        var log = new StringWriter();

        var code = await NewConverter(runner, log).RunAsync(Opts(t));

        Assert.Equal(0, code);
        var outDir = t.Combine("out");
        var lesson = Path.Combine(outDir, "2.4");
        Assert.True(File.Exists(Path.Combine(lesson, "master.m3u8")));
        Assert.True(File.Exists(Path.Combine(lesson, "1080p", "seg_0000.ts")));
        Assert.False(Directory.Exists(Path.Combine(outDir, "2.4.tmp")));
        Assert.StartsWith("WEBVTT", File.ReadAllText(Path.Combine(lesson, "sottotitoli.vtt")));
        Assert.True(File.Exists(Path.Combine(outDir, "_allegati", "2.4", "appunti.pdf")));
        Assert.True(File.Exists(Path.Combine(outDir, ".state.json")));

        // ffmpeg lanciato con cwd = <n>.tmp
        var ff = runner.Calls.Single(c => c.FileName == "ffmpeg");
        Assert.Equal(Path.Combine(outDir, "2.4.tmp"), ff.WorkingDirectory);

        // manifest
        var m = JsonSerializer.Deserialize<LessonManifest>(File.ReadAllText(Path.Combine(lesson, "manifest.json")), JsonDefaults.Options)!;
        Assert.Equal("2.4", m.Numero);
        Assert.Equal("Da chat", m.TitoloCartella);
        Assert.Equal(573.8, m.DurataSecondi);
        Assert.Equal(["1080p", "720p", "480p"], m.Hls!.Renditions.Select(r => r.Name).ToArray());
        Assert.Equal("sottotitoli.vtt", m.Hls.Sottotitoli);
        Assert.Equal("2026-11-19T10:00:00Z", m.GeneratoIl);
        var att = Assert.Single(m.Allegati);
        Assert.Equal("appunti.pdf", att.File);
        Assert.Equal("Appunti.pdf", att.NomeDownload);
        Assert.Equal(Hashing.Sha256File(Path.Combine(outDir, "_allegati", "2.4", "appunti.pdf")), att.Sha256);
        Assert.Contains("\"durataSecondi\"", File.ReadAllText(Path.Combine(lesson, "manifest.json")));

        // SHA256SUMS: copre tutti i file (manifest incluso), non gli allegati, e i sha sono corretti
        var lines = File.ReadAllLines(Path.Combine(lesson, "SHA256SUMS"));
        var listed = lines.Select(l => l[66..]).ToList();
        Assert.Contains("manifest.json", listed);
        Assert.Contains("master.m3u8", listed);
        Assert.Contains("480p/seg_0000.ts", listed);
        Assert.DoesNotContain(listed, p => p.Contains("appunti") || p.Contains("SHA256SUMS") || p.Contains('\\'));
        foreach (var l in lines)
            Assert.Equal(l[..64], Hashing.Sha256File(Path.Combine(lesson, l[66..].Replace('/', Path.DirectorySeparatorChar))));
        Assert.Equal("  ", lines[0].Substring(64, 2));
    }

    [Fact]
    public async Task Lezione_invariata_viene_saltata_senza_lanciare_ffmpeg()
    {
        using var t = new TempDir();
        BuildSource(t);
        var runner = NewRunner();
        var conv = NewConverter(runner, new StringWriter());
        Assert.Equal(0, await conv.RunAsync(Opts(t)));
        Assert.Single(runner.Calls, c => c.FileName == "ffmpeg");

        var log2 = new StringWriter();
        var runner2 = NewRunner();
        Assert.Equal(0, await NewConverter(runner2, log2).RunAsync(Opts(t)));
        Assert.DoesNotContain(runner2.Calls, c => c.FileName == "ffmpeg");
        Assert.Contains("saltata", log2.ToString());
    }

    [Fact]
    public async Task Sorgente_modificata_riconverte()
    {
        using var t = new TempDir();
        BuildSource(t);
        await NewConverter(NewRunner(), new StringWriter()).RunAsync(Opts(t));
        File.WriteAllText(t.Combine(@"src\Modulo 2 - Agenti\2.4 - Da chat\2.4 - Da chat.mp4"), "fake-video-piu-lungo");
        var runner = NewRunner();
        await NewConverter(runner, new StringWriter()).RunAsync(Opts(t));
        Assert.Single(runner.Calls, c => c.FileName == "ffmpeg");
    }

    [Fact]
    public async Task Cambio_encoder_riconverte()
    {
        using var t = new TempDir();
        BuildSource(t);
        await NewConverter(NewRunner(), new StringWriter()).RunAsync(Opts(t, encoder: "x264"));
        var runner = NewRunner();
        await NewConverter(runner, new StringWriter()).RunAsync(Opts(t, encoder: "nvenc"));
        Assert.Single(runner.Calls, c => c.FileName == "ffmpeg");
    }

    [Fact]
    public async Task Dry_run_non_scrive_niente_e_non_lancia_ffmpeg()
    {
        using var t = new TempDir();
        BuildSource(t);
        var runner = NewRunner();
        var log = new StringWriter();
        Assert.Equal(0, await NewConverter(runner, log).RunAsync(Opts(t, dry: true)));
        Assert.DoesNotContain(runner.Calls, c => c.FileName == "ffmpeg");
        Assert.False(Directory.Exists(t.Combine("out", "2.4")));
        Assert.False(File.Exists(t.Combine("out", ".state.json")));
        Assert.Contains("da convertire", log.ToString());
    }

    [Fact]
    public async Task Fallimento_ffmpeg_da_codice_1_non_scrive_stato_e_continua_con_le_altre()
    {
        using var t = new TempDir();
        BuildSource(t);
        t.Touch(@"src\Modulo 2 - Agenti\2.5 - Altra\2.5 - Altra.mp4", "altro");
        var runner = NewRunner(call =>
            call.FileName == "ffmpeg" && call.WorkingDirectory!.EndsWith("2.4.tmp")
                ? new ProcessResult(1, "", "boom")
                : null);
        var log = new StringWriter();

        var code = await NewConverter(runner, log).RunAsync(Opts(t));

        Assert.Equal(1, code);
        Assert.False(Directory.Exists(t.Combine("out", "2.4")));
        Assert.True(File.Exists(t.Combine("out", "2.5", "manifest.json")));
        var state = Converter.LoadState(t.Combine("out"));
        Assert.DoesNotContain("2.4", state.Keys);
        Assert.Contains("2.5", state.Keys);
        Assert.Contains("boom", log.ToString());
    }

    [Fact]
    public async Task Tmp_residuo_viene_cancellato_prima_di_ripartire()
    {
        using var t = new TempDir();
        BuildSource(t);
        var stale = t.Touch(@"out\2.4.tmp\residuo.bin");
        Assert.True(File.Exists(stale));
        await NewConverter(NewRunner(), new StringWriter()).RunAsync(Opts(t));
        Assert.False(File.Exists(stale));
        Assert.False(File.Exists(t.Combine("out", "2.4", "residuo.bin")));
    }

    [Fact]
    public async Task Lezione_di_soli_allegati_ha_hls_null_e_nessun_ffmpeg()
    {
        using var t = new TempDir();
        t.Touch(@"src\Modulo 4 - Produzione\4.1 - MCP\4.1 - Appunti.pdf", "pdf");
        var runner = NewRunner();
        Assert.Equal(0, await NewConverter(runner, new StringWriter()).RunAsync(Opts(t)));
        Assert.DoesNotContain(runner.Calls, c => c.FileName is "ffmpeg" or "ffprobe");
        var json = JsonDocument.Parse(File.ReadAllText(t.Combine("out", "4.1", "manifest.json")));
        Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("hls").ValueKind);
        Assert.True(File.Exists(t.Combine("out", "_allegati", "4.1", "appunti.pdf")));
        Assert.True(File.Exists(t.Combine("out", "4.1", "SHA256SUMS")));
    }

    [Fact]
    public async Task Encoder_auto_sceglie_nvenc_se_il_test_riesce_altrimenti_x264()
    {
        using var t = new TempDir();
        BuildSource(t);
        var ok = NewRunner();
        await NewConverter(ok, new StringWriter()).RunAsync(Opts(t, encoder: "auto"));
        Assert.Contains("h264_nvenc", ok.Calls.Single(c => c.FileName == "ffmpeg" && c.WorkingDirectory is not null).Args);

        using var t2 = new TempDir();
        BuildSource(t2);
        var ko = NewRunner(call => call.Args.Contains("lavfi") ? new ProcessResult(1, "", "no nvenc") : null);
        await NewConverter(ko, new StringWriter()).RunAsync(Opts(t2, encoder: "auto"));
        Assert.Contains("libx264", ko.Calls.Single(c => c.FileName == "ffmpeg" && c.WorkingDirectory is not null).Args);
    }

    [Fact]
    public void ParseProbe_legge_durata_dimensioni_fps_e_audio()
    {
        var p = Converter.ParseProbe("""
            {"streams":[{"codec_type":"video","width":1280,"height":720,"avg_frame_rate":"30000/1001"},{"codec_type":"audio"}],
             "format":{"duration":"12.5"}}
            """);
        Assert.Equal(12.5, p.Duration);
        Assert.Equal(720, p.Height);
        Assert.Equal(29.97, p.Fps, 2);
        Assert.True(p.HasAudio);
    }
}
