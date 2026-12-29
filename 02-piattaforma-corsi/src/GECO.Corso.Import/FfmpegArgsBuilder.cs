using System.Globalization;

namespace GECO.Corso.Import;

public enum VideoEncoder { X264, Nvenc }

public sealed record Rendition(string Name, int Height, int VideoKbps, int MaxrateKbps, int BufsizeKbps);

public sealed record FfmpegPlan(IReadOnlyList<string> Args, IReadOnlyList<Rendition> Renditions, int GopFrames);

/// <summary>Costruisce il comando ffmpeg a singolo passaggio con la scala delle qualità HLS.</summary>
public static class FfmpegArgsBuilder
{
    public const int SegmentSeconds = 6;

    private static readonly Rendition[] Ladder =
    [
        new("1080p", 1080, 4000, 4400, 8000),
        new("720p", 720, 2500, 2750, 5000),
        new("480p", 480, 1000, 1100, 2000),
    ];

    /// <summary>Scala tagliata: niente qualità più alte della sorgente; sorgente sotto i 480 = una sola qualità all'altezza sorgente.</summary>
    public static IReadOnlyList<Rendition> SelectRenditions(int sourceHeight)
    {
        var kept = Ladder.Where(r => r.Height <= sourceHeight).ToList();
        if (kept.Count > 0) return kept;
        var h = Math.Max(2, sourceHeight - sourceHeight % 2);
        var low = Ladder[^1];
        return [new Rendition(h + "p", h, low.VideoKbps, low.MaxrateKbps, low.BufsizeKbps)];
    }

    public static int GopFrames(double fps)
    {
        if (double.IsNaN(fps) || fps < 1 || fps > 120) fps = 30;
        return Math.Max(1, (int)Math.Round(fps * SegmentSeconds));
    }

    /// <summary>
    /// Gli argomenti sono relativi alla cartella di lavoro (cwd = &lt;n&gt;.tmp): l'output va in "%v/..." con %v = nome qualità.
    /// </summary>
    public static FfmpegPlan Build(string inputPath, int width, int height, double fps, VideoEncoder encoder, bool hasAudio)
    {
        var renditions = SelectRenditions(height);
        var n = renditions.Count;
        var gop = GopFrames(fps);
        var inv = CultureInfo.InvariantCulture;

        var a = new List<string> { "-hide_banner", "-nostdin", "-y", "-loglevel", "error", "-i", inputPath };

        // filter_complex: split solo se serve più di una qualità.
        var filter = new System.Text.StringBuilder();
        if (n == 1)
        {
            filter.Append(inv, $"[0:v:0]scale=-2:{renditions[0].Height}[v0]");
        }
        else
        {
            filter.Append(inv, $"[0:v:0]split={n}");
            for (var i = 0; i < n; i++) filter.Append(inv, $"[s{i}]");
            for (var i = 0; i < n; i++) filter.Append(inv, $";[s{i}]scale=-2:{renditions[i].Height}[v{i}]");
        }
        a.AddRange(["-filter_complex", filter.ToString()]);

        for (var i = 0; i < n; i++) a.AddRange(["-map", $"[v{i}]"]);
        if (hasAudio) for (var i = 0; i < n; i++) a.AddRange(["-map", "0:a:0"]);

        if (encoder == VideoEncoder.Nvenc)
        {
            a.AddRange(["-c:v", "h264_nvenc", "-preset", "p5", "-rc", "vbr", "-forced-idr", "1", "-no-scenecut", "1"]);
        }
        else
        {
            a.AddRange(["-c:v", "libx264", "-preset", "medium", "-sc_threshold", "0"]);
        }
        a.AddRange(["-profile:v", "high", "-pix_fmt", "yuv420p"]);
        for (var i = 0; i < n; i++)
        {
            var r = renditions[i];
            a.AddRange([
                $"-b:v:{i}", $"{r.VideoKbps}k",
                $"-maxrate:v:{i}", $"{r.MaxrateKbps}k",
                $"-bufsize:v:{i}", $"{r.BufsizeKbps}k",
            ]);
        }

        // GOP fisso: i keyframe cadono sui multipli di 6 s in tutte le qualità (segmenti allineati).
        a.AddRange(["-fps_mode", "cfr", "-g", gop.ToString(inv), "-keyint_min", gop.ToString(inv),
                    "-force_key_frames", $"expr:gte(t,n_forced*{SegmentSeconds})"]);

        if (hasAudio) a.AddRange(["-c:a", "aac", "-b:a", "128k", "-ac", "2", "-ar", "48000"]);

        a.AddRange([
            "-f", "hls",
            "-hls_time", SegmentSeconds.ToString(inv),
            "-hls_playlist_type", "vod",
            "-hls_flags", "independent_segments",
            "-hls_segment_type", "mpegts",
            "-hls_segment_filename", "%v/seg_%04d.ts",
            "-master_pl_name", "master.m3u8",
            "-var_stream_map", VarStreamMap(renditions, hasAudio),
            "%v/index.m3u8",
        ]);

        return new FfmpegPlan(a, renditions, gop);
    }

    public static string VarStreamMap(IReadOnlyList<Rendition> renditions, bool hasAudio) =>
        string.Join(' ', renditions.Select((r, i) => hasAudio ? $"v:{i},a:{i},name:{r.Name}" : $"v:{i},name:{r.Name}"));

    /// <summary>Test di 1 secondo con h264_nvenc, per la scelta "auto".</summary>
    public static IReadOnlyList<string> NvencProbeArgs() =>
        ["-hide_banner", "-nostdin", "-y", "-loglevel", "error", "-f", "lavfi", "-i", "color=c=black:s=640x360:d=1",
         "-c:v", "h264_nvenc", "-f", "null", "-"];
}
