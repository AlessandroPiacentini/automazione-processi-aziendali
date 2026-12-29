using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GECO.Corso.Import;

public static class ToolInfo
{
    public const string Version = "1.0.0";
}

public static class Hashing
{
    public static string Sha256File(string path)
    {
        using var fs = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(fs));
    }

    public static string Sha256Text(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}

// --- Modelli JSON (camelCase, nomi in italiano come da contratto con la piattaforma) ---

public sealed record ManifestRendition(string Name, int Height, int BitrateKbps);

public sealed record ManifestHls(string Master, List<ManifestRendition> Renditions, string? Sottotitoli);

public sealed record ManifestAttachment(string File, string NomeVisualizzato, string NomeDownload, long Size, string Sha256);

public sealed record LessonManifest(
    string Numero,
    string TitoloCartella,
    double DurataSecondi,
    ManifestHls? Hls,
    List<ManifestAttachment> Allegati,
    string GeneratoIl,
    string ToolVersion);

public sealed record ConvertLessonState(long SourceSize, long SourceMtimeTicks, string? SrtSha256, string ArgsHash, string AttachmentsHash);

public static class JsonDefaults
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };
}

public sealed record ConvertOptions(
    string Source,
    string Out,
    HashSet<string>? Only,
    string Encoder, // auto | nvenc | x264
    bool DryRun);

public sealed record ProbeInfo(double Duration, int Width, int Height, double Fps, bool HasAudio);

public sealed class Converter
{
    public const string StateFileName = ".state.json";

    private readonly IProcessRunner _runner;
    private readonly string _ffmpeg;
    private readonly string _ffprobe;
    private readonly TextWriter _log;
    private readonly TimeProvider _time;

    public Converter(IProcessRunner runner, string ffmpegPath, string ffprobePath, TextWriter log, TimeProvider? time = null)
    {
        _runner = runner;
        _ffmpeg = ffmpegPath;
        _ffprobe = ffprobePath;
        _log = log;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>Converte le lezioni selezionate. Codice di uscita 0 solo se nessuna lezione è fallita.</summary>
    public async Task<int> RunAsync(ConvertOptions opt, CancellationToken ct = default)
    {
        var lessons = LessonFolderParser.Scan(opt.Source)
            .Where(l => opt.Only is null || opt.Only.Contains(l.Number)).ToList();
        if (lessons.Count == 0)
        {
            _log.WriteLine("Nessuna lezione trovata (controlla --source / --only).");
            return 1;
        }
        Directory.CreateDirectory(opt.Out);

        var encoder = await ResolveEncoderAsync(opt.Encoder, lessons.Any(l => l.Mp4Path is not null), ct);
        _log.WriteLine($"Encoder: {(encoder == VideoEncoder.Nvenc ? "h264_nvenc" : "libx264")} - lezioni: {lessons.Count}{(opt.DryRun ? " (dry-run)" : "")}");

        var state = LoadState(opt.Out);
        var failed = 0;
        var i = 0;
        foreach (var lesson in lessons)
        {
            i++;
            var prefix = $"[{i}/{lessons.Count}] {lesson.Number} - {lesson.Title}";
            try
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var outcome = await ProcessLessonAsync(lesson, opt, encoder, state, ct);
                _log.WriteLine($"{prefix}: {outcome} ({sw.Elapsed:hh\\:mm\\:ss})");
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                failed++;
                _log.WriteLine($"{prefix}: ERRORE - {ex.Message}");
            }
        }
        _log.WriteLine(failed == 0 ? "Fatto." : $"Terminato con {failed} lezioni fallite.");
        return failed == 0 ? 0 : 1;
    }

    private async Task<VideoEncoder> ResolveEncoderAsync(string requested, bool needsVideo, CancellationToken ct)
    {
        switch (requested.ToLowerInvariant())
        {
            case "nvenc": return VideoEncoder.Nvenc;
            case "x264": return VideoEncoder.X264;
            case "auto" or "":
                if (!needsVideo) return VideoEncoder.X264;
                try
                {
                    var r = await _runner.RunAsync(_ffmpeg, FfmpegArgsBuilder.NvencProbeArgs(), null, ct);
                    return r.Ok ? VideoEncoder.Nvenc : VideoEncoder.X264;
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { return VideoEncoder.X264; }
            default:
                throw new ArgumentException($"Encoder sconosciuto: {requested} (usa nvenc, x264 o auto).");
        }
    }

    private async Task<string> ProcessLessonAsync(LessonSource lesson, ConvertOptions opt, VideoEncoder encoder,
        Dictionary<string, ConvertLessonState> state, CancellationToken ct)
    {
        var finalDir = Path.Combine(opt.Out, lesson.Number);
        var tmpDir = Path.Combine(opt.Out, lesson.Number + ".tmp");

        ProbeInfo? probe = null;
        FfmpegPlan? plan = null;
        long size = 0, mtime = 0;
        string? srtSha = lesson.SrtPath is null ? null : Hashing.Sha256File(lesson.SrtPath);
        string argsHash = "solo-allegati";

        if (lesson.Mp4Path is not null)
        {
            var fi = new FileInfo(lesson.Mp4Path);
            size = fi.Length;
            mtime = fi.LastWriteTimeUtc.Ticks;
            probe = await ProbeAsync(lesson.Mp4Path, ct);
            plan = FfmpegArgsBuilder.Build(lesson.Mp4Path, probe.Width, probe.Height, probe.Fps, encoder, probe.HasAudio);
            argsHash = Hashing.Sha256Text(string.Join('\0', plan.Args));
        }
        var attachmentsHash = Hashing.Sha256Text(string.Join('\n',
            lesson.Attachments.Select(a => a.Slug + ":" + Hashing.Sha256File(a.Path))));
        var current = new ConvertLessonState(size, mtime, srtSha, argsHash, attachmentsHash);

        if (state.TryGetValue(lesson.Number, out var old) && old == current && File.Exists(Path.Combine(finalDir, "manifest.json")))
            return "invariata, saltata";

        var what = plan is null
            ? "solo allegati"
            : $"{string.Join("+", plan.Renditions.Select(r => r.Name))}, {probe!.Duration:F0}s, GOP {plan.GopFrames}";
        if (opt.DryRun) return $"da convertire ({what})";

        // Cartella temporanea: si parte sempre da zero.
        if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, recursive: true);
        Directory.CreateDirectory(tmpDir);

        string? vttName = null;
        if (plan is not null)
        {
            foreach (var r in plan.Renditions) Directory.CreateDirectory(Path.Combine(tmpDir, r.Name));
            _log.WriteLine($"    ffmpeg: {what}");
            var res = await _runner.RunAsync(_ffmpeg, plan.Args, tmpDir, ct);
            if (!res.Ok)
                throw new InvalidOperationException($"ffmpeg ha fallito (codice {res.ExitCode}): {Tail(res.StdErr)}");
            if (!File.Exists(Path.Combine(tmpDir, "master.m3u8")))
                throw new InvalidOperationException("ffmpeg non ha prodotto master.m3u8.");
            if (lesson.SrtPath is not null)
            {
                vttName = "sottotitoli.vtt";
                SrtToVtt.ConvertFile(lesson.SrtPath, Path.Combine(tmpDir, vttName));
            }
        }

        // Allegati: copia in _allegati/<n>/<slug>, sha solo nel manifest.
        var attDir = Path.Combine(opt.Out, "_allegati", lesson.Number);
        var manifestAtt = new List<ManifestAttachment>();
        foreach (var a in lesson.Attachments)
        {
            var fi = new FileInfo(a.Path);
            manifestAtt.Add(new ManifestAttachment(a.Slug, a.DisplayName, a.DownloadName, fi.Length, Hashing.Sha256File(a.Path)));
        }

        var manifest = new LessonManifest(
            lesson.Number,
            lesson.Title,
            probe is null ? 0 : Math.Round(probe.Duration, 1),
            plan is null
                ? null
                : new ManifestHls("master.m3u8",
                    plan.Renditions.Select(r => new ManifestRendition(r.Name, r.Height, r.VideoKbps)).ToList(),
                    vttName),
            manifestAtt,
            _time.GetUtcNow().UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
            ToolInfo.Version);
        File.WriteAllText(Path.Combine(tmpDir, "manifest.json"),
            JsonSerializer.Serialize(manifest, JsonDefaults.Options), new UTF8Encoding(false));
        WriteSha256Sums(tmpDir);

        // Allegati sul posto (prima dello scambio finale).
        SyncAttachments(lesson, attDir);

        // Scambio atomico: .tmp -> cartella finale.
        var oldDir = Path.Combine(opt.Out, lesson.Number + ".old");
        if (Directory.Exists(oldDir)) Directory.Delete(oldDir, true);
        if (Directory.Exists(finalDir)) Directory.Move(finalDir, oldDir);
        Directory.Move(tmpDir, finalDir);
        if (Directory.Exists(oldDir)) Directory.Delete(oldDir, true);

        state[lesson.Number] = current;
        SaveState(opt.Out, state);
        return $"convertita ({what})";
    }

    private static void SyncAttachments(LessonSource lesson, string attDir)
    {
        if (lesson.Attachments.Count == 0)
        {
            if (Directory.Exists(attDir)) Directory.Delete(attDir, true);
            return;
        }
        Directory.CreateDirectory(attDir);
        var wanted = lesson.Attachments.Select(a => a.Slug).ToHashSet(StringComparer.Ordinal);
        foreach (var f in Directory.GetFiles(attDir))
            if (!wanted.Contains(Path.GetFileName(f))) File.Delete(f);
        foreach (var a in lesson.Attachments)
            File.Copy(a.Path, Path.Combine(attDir, a.Slug), overwrite: true);
    }

    /// <summary>SHA256SUMS: "&lt;sha256&gt;  &lt;percorso relativo&gt;" per ogni file della cartella (tranne se stesso).</summary>
    public static void WriteSha256Sums(string dir)
    {
        var sb = new StringBuilder();
        var files = Directory.GetFiles(dir, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(dir, f).Replace('\\', '/'))
            .Where(r => r != "SHA256SUMS")
            .OrderBy(r => r, StringComparer.Ordinal);
        foreach (var rel in files)
            sb.Append(Hashing.Sha256File(Path.Combine(dir, rel))).Append("  ").Append(rel).Append('\n');
        File.WriteAllText(Path.Combine(dir, "SHA256SUMS"), sb.ToString(), new UTF8Encoding(false));
    }

    public async Task<ProbeInfo> ProbeAsync(string mp4, CancellationToken ct)
    {
        var res = await _runner.RunAsync(_ffprobe,
            ["-v", "error", "-print_format", "json", "-show_format", "-show_streams", mp4], null, ct);
        if (!res.Ok) throw new InvalidOperationException($"ffprobe ha fallito: {Tail(res.StdErr)}");
        return ParseProbe(res.StdOut);
    }

    public static ProbeInfo ParseProbe(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var duration = 0d;
        if (root.TryGetProperty("format", out var fmt) && fmt.TryGetProperty("duration", out var d))
            duration = ReadDouble(d);
        int w = 0, h = 0;
        double fps = 0;
        var hasAudio = false;
        if (root.TryGetProperty("streams", out var streams))
        {
            foreach (var s in streams.EnumerateArray())
            {
                var type = s.TryGetProperty("codec_type", out var t) ? t.GetString() : null;
                if (type == "audio") hasAudio = true;
                if (type == "video" && w == 0)
                {
                    w = s.GetProperty("width").GetInt32();
                    h = s.GetProperty("height").GetInt32();
                    fps = ParseFraction(s, "avg_frame_rate");
                    if (fps <= 0) fps = ParseFraction(s, "r_frame_rate");
                    if (duration <= 0 && s.TryGetProperty("duration", out var sd)) duration = ReadDouble(sd);
                }
            }
        }
        if (w == 0 || h == 0) throw new InvalidOperationException("Nessuno stream video nel file.");
        return new ProbeInfo(duration, w, h, fps, hasAudio);
    }

    private static double ReadDouble(JsonElement e) =>
        e.ValueKind == JsonValueKind.Number ? e.GetDouble()
        : double.TryParse(e.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;

    private static double ParseFraction(JsonElement stream, string prop)
    {
        if (!stream.TryGetProperty(prop, out var e) || e.GetString() is not { } s) return 0;
        var parts = s.Split('/');
        if (parts.Length == 2
            && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var n)
            && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && d > 0)
            return n / d;
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;
    }

    private static string Tail(string s)
    {
        s = s.Trim();
        return s.Length <= 1500 ? s : "..." + s[^1500..];
    }

    public static Dictionary<string, ConvertLessonState> LoadState(string outDir)
    {
        var path = Path.Combine(outDir, StateFileName);
        if (!File.Exists(path)) return new();
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, ConvertLessonState>>(File.ReadAllText(path), JsonDefaults.Options) ?? new();
        }
        catch (JsonException) { return new(); }
    }

    public static void SaveState(string outDir, Dictionary<string, ConvertLessonState> state)
    {
        var path = Path.Combine(outDir, StateFileName);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(state, JsonDefaults.Options), new UTF8Encoding(false));
        File.Move(tmp, path, overwrite: true);
    }
}
