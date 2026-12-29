using GECO.Corso.Import;

namespace GECO.Corso.UnitTests.Import;

public class FfmpegArgsBuilderTests
{
    private static string ValueAfter(IReadOnlyList<string> args, string flag)
    {
        var i = args.ToList().IndexOf(flag);
        Assert.True(i >= 0, $"flag {flag} assente");
        return args[i + 1];
    }

    [Theory]
    [InlineData(1080, "1080p,720p,480p")]
    [InlineData(1440, "1080p,720p,480p")]
    [InlineData(720, "720p,480p")]
    [InlineData(600, "480p")]
    [InlineData(480, "480p")]
    [InlineData(360, "360p")]
    public void Scala_tagliata_in_base_alla_sorgente(int sourceHeight, string expected) =>
        Assert.Equal(expected, string.Join(",", FfmpegArgsBuilder.SelectRenditions(sourceHeight).Select(r => r.Name)));

    [Fact]
    public void Sorgente_piccola_usa_bitrate_della_480p()
    {
        var r = FfmpegArgsBuilder.SelectRenditions(360).Single();
        Assert.Equal(360, r.Height);
        Assert.Equal(1000, r.VideoKbps);
    }

    [Theory]
    [InlineData(30, 180)]
    [InlineData(29.97, 180)]
    [InlineData(25, 150)]
    [InlineData(60, 360)]
    [InlineData(0, 180)] // fps sconosciuti: 30
    public void Gop_dai_fps(double fps, int expected) => Assert.Equal(expected, FfmpegArgsBuilder.GopFrames(fps));

    [Theory]
    [InlineData(1080, VideoEncoder.X264, "v:0,a:0,name:1080p v:1,a:1,name:720p v:2,a:2,name:480p")]
    [InlineData(720, VideoEncoder.Nvenc, "v:0,a:0,name:720p v:1,a:1,name:480p")]
    [InlineData(360, VideoEncoder.X264, "v:0,a:0,name:360p")]
    public void VarStreamMap_coerente_con_numero_di_qualita(int h, VideoEncoder enc, string expected)
    {
        var plan = FfmpegArgsBuilder.Build("in.mp4", h * 16 / 9, h, 30, enc, hasAudio: true);
        Assert.Equal(expected, ValueAfter(plan.Args, "-var_stream_map"));
    }

    [Theory]
    [InlineData(1080, 3)]
    [InlineData(720, 2)]
    [InlineData(360, 1)]
    public void Map_e_filtri_coerenti_per_1_2_3_qualita(int h, int n)
    {
        var plan = FfmpegArgsBuilder.Build("in.mp4", 1920, h, 30, VideoEncoder.X264, hasAudio: true);
        Assert.Equal(n, plan.Renditions.Count);
        var maps = plan.Args.Where((a, i) => i > 0 && plan.Args[i - 1] == "-map").ToList();
        for (var i = 0; i < n; i++) Assert.Contains($"[v{i}]", maps);
        Assert.Equal(n, maps.Count(m => m == "0:a:0"));
        Assert.Equal(2 * n, maps.Count);

        var filter = ValueAfter(plan.Args, "-filter_complex");
        for (var i = 0; i < n; i++) Assert.Contains($"scale=-2:{plan.Renditions[i].Height}[v{i}]", filter);
        if (n > 1) Assert.StartsWith($"[0:v:0]split={n}", filter); else Assert.DoesNotContain("split", filter);
        // Un bitrate per ogni qualità
        for (var i = 0; i < n; i++) Assert.Contains($"-b:v:{i}", plan.Args);
        Assert.DoesNotContain($"-b:v:{n}", plan.Args);
    }

    [Fact]
    public void Senza_audio_niente_map_audio_e_var_stream_map_solo_video()
    {
        var plan = FfmpegArgsBuilder.Build("in.mp4", 1920, 1080, 30, VideoEncoder.X264, hasAudio: false);
        Assert.DoesNotContain("0:a:0", plan.Args);
        Assert.DoesNotContain("-c:a", plan.Args);
        Assert.Equal("v:0,name:1080p v:1,name:720p v:2,name:480p", ValueAfter(plan.Args, "-var_stream_map"));
    }

    [Fact]
    public void Flag_hls_gop_e_bitrate_presenti_x264()
    {
        var plan = FfmpegArgsBuilder.Build("in.mp4", 1920, 1080, 30, VideoEncoder.X264, true);
        var a = plan.Args;
        Assert.Equal("6", ValueAfter(a, "-hls_time"));
        Assert.Equal("vod", ValueAfter(a, "-hls_playlist_type"));
        Assert.Equal("independent_segments", ValueAfter(a, "-hls_flags"));
        Assert.Equal("mpegts", ValueAfter(a, "-hls_segment_type"));
        Assert.Equal("master.m3u8", ValueAfter(a, "-master_pl_name"));
        Assert.Equal("%v/seg_%04d.ts", ValueAfter(a, "-hls_segment_filename"));
        Assert.Equal("%v/index.m3u8", a[^1]);
        Assert.Equal("180", ValueAfter(a, "-g"));
        Assert.Equal("180", ValueAfter(a, "-keyint_min"));
        Assert.Equal("expr:gte(t,n_forced*6)", ValueAfter(a, "-force_key_frames"));
        Assert.Equal("0", ValueAfter(a, "-sc_threshold"));
        Assert.Equal("libx264", ValueAfter(a, "-c:v"));
        Assert.Equal("aac", ValueAfter(a, "-c:a"));
        Assert.Equal("128k", ValueAfter(a, "-b:a"));
        Assert.Equal("2", ValueAfter(a, "-ac"));
        Assert.Equal("4000k", ValueAfter(a, "-b:v:0"));
        Assert.Equal("4400k", ValueAfter(a, "-maxrate:v:0"));
        Assert.Equal("8000k", ValueAfter(a, "-bufsize:v:0"));
        Assert.Equal("2500k", ValueAfter(a, "-b:v:1"));
        Assert.Equal("2750k", ValueAfter(a, "-maxrate:v:1"));
        Assert.Equal("5000k", ValueAfter(a, "-bufsize:v:1"));
        Assert.Equal("1000k", ValueAfter(a, "-b:v:2"));
        Assert.Equal("1100k", ValueAfter(a, "-maxrate:v:2"));
        Assert.Equal("2000k", ValueAfter(a, "-bufsize:v:2"));
    }

    [Fact]
    public void Nvenc_usa_preset_p5_vbr_e_forced_idr()
    {
        var plan = FfmpegArgsBuilder.Build("in.mp4", 1920, 1080, 25, VideoEncoder.Nvenc, true);
        Assert.Equal("h264_nvenc", ValueAfter(plan.Args, "-c:v"));
        Assert.Equal("p5", ValueAfter(plan.Args, "-preset"));
        Assert.Equal("vbr", ValueAfter(plan.Args, "-rc"));
        Assert.Equal("1", ValueAfter(plan.Args, "-forced-idr"));
        Assert.Equal("150", ValueAfter(plan.Args, "-g")); // 25 fps * 6
        Assert.DoesNotContain("-sc_threshold", plan.Args);
    }
}
