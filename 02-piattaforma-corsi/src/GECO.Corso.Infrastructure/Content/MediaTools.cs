using System.Diagnostics;
using System.Globalization;
using System.Text;
using GECO.Corso.Import;
using Microsoft.Extensions.Options;

namespace GECO.Corso.Infrastructure.Content;

/// <summary>ffmpeg/ffprobe dietro un'interfaccia: i test non lanciano processi veri.</summary>
public interface IMediaTools
{
    Task<ProbeInfo> ProbeAsync(string sorgente, CancellationToken ct);

    /// <summary>Converte in HLS (qualità 1080/720/480 secondo la sorgente) dentro la cartella di destinazione già creata.</summary>
    Task ConvertiHlsAsync(string sorgente, string destinazione, ProbeInfo probe, Action<int> progresso, CancellationToken ct);

    /// <summary>Estrae il fotogramma più ricco di contenuto tra 9 campioni. False se non riesce (non è un errore grave).</summary>
    Task<bool> EstraiPosterAsync(string sorgente, double durataSecondi, string jpgPath, CancellationToken ct);
}

public class MediaTools(IOptions<CorsoOptions> opts) : IMediaTools
{
    private readonly IProcessRunner _runner = new ProcessRunner();
    private string Ffmpeg => opts.Value.FfmpegPath is { Length: > 0 } p ? p : ToolLocator.Find("ffmpeg");
    private string Ffprobe => opts.Value.FfprobePath is { Length: > 0 } p ? p : ToolLocator.Find("ffprobe");

    public async Task<ProbeInfo> ProbeAsync(string sorgente, CancellationToken ct)
    {
        var res = await _runner.RunAsync(Ffprobe, ["-v", "error", "-print_format", "json", "-show_format", "-show_streams", sorgente], null, ct);
        if (!res.Ok) throw new InvalidOperationException("Il file non sembra un video valido.");
        return Converter.ParseProbe(res.StdOut);
    }

    public async Task ConvertiHlsAsync(string sorgente, string destinazione, ProbeInfo probe, Action<int> progresso, CancellationToken ct)
    {
        var plan = FfmpegArgsBuilder.Build(sorgente, probe.Width, probe.Height, probe.Fps, VideoEncoder.X264, probe.HasAudio);
        var args = plan.Args.ToList();
        // Il server non ha GPU: un preset più veloce di "medium" tiene la conversione entro tempi ragionevoli.
        var i = args.IndexOf("-preset");
        if (i >= 0 && i + 1 < args.Count) args[i + 1] = opts.Value.X264Preset;
        args.InsertRange(3, ["-progress", "pipe:1", "-nostats"]); // dopo -hide_banner -nostdin -y... l'ordine delle opzioni globali non conta

        foreach (var r in plan.Renditions) Directory.CreateDirectory(Path.Combine(destinazione, r.Name));

        var psi = new ProcessStartInfo(Ffmpeg)
        {
            WorkingDirectory = destinazione,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        using var p = new Process { StartInfo = psi };
        p.Start();
        p.StandardInput.Close();

        var errore = new StringBuilder();
        var errTask = Task.Run(async () =>
        {
            string? riga;
            while ((riga = await p.StandardError.ReadLineAsync(ct)) is not null)
            {
                errore.AppendLine(riga);
                if (errore.Length > 8000) errore.Remove(0, errore.Length - 4000);
            }
        }, ct);

        var durataUs = Math.Max(1, probe.Duration * 1_000_000);
        var ultimo = -1;
        try
        {
            string? line;
            while ((line = await p.StandardOutput.ReadLineAsync(ct)) is not null)
            {
                if (!line.StartsWith("out_time_us=", StringComparison.Ordinal)) continue;
                if (!long.TryParse(line.AsSpan(12), NumberStyles.Integer, CultureInfo.InvariantCulture, out var us)) continue;
                var pct = (int)Math.Clamp(us * 100 / durataUs, 0, 99);
                if (pct != ultimo) { ultimo = pct; progresso(pct); }
            }
            await p.WaitForExitAsync(ct);
            await errTask;
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(entireProcessTree: true); } catch { /* già terminato */ }
            throw;
        }

        if (p.ExitCode != 0)
            throw new InvalidOperationException("ffmpeg non è riuscito a convertire il video: " + Tail(errore.ToString()));
        if (!File.Exists(Path.Combine(destinazione, "master.m3u8")))
            throw new InvalidOperationException("La conversione non ha prodotto la playlist del video.");
        progresso(100);
    }

    public async Task<bool> EstraiPosterAsync(string sorgente, double durataSecondi, string jpgPath, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(jpgPath)!);
        var tmpDir = Path.Combine(Path.GetDirectoryName(jpgPath)!, ".cand-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmpDir);
        try
        {
            string? migliore = null;
            long dim = 0;
            for (var i = 0; i < 9; i++)
            {
                var t = Math.Max(3, Math.Round(durataSecondi * (0.08 + 0.08 * i), 1));
                var cand = Path.Combine(tmpDir, i + ".jpg");
                var r = await _runner.RunAsync(Ffmpeg,
                    ["-hide_banner", "-loglevel", "error", "-y", "-ss", t.ToString(CultureInfo.InvariantCulture), "-i", sorgente,
                     "-frames:v", "1", "-vf", "scale=1600:-2", "-q:v", "3", cand], null, ct);
                if (r.Ok && File.Exists(cand) && new FileInfo(cand).Length > dim) { migliore = cand; dim = new FileInfo(cand).Length; }
            }
            if (migliore is null) return false;
            File.Move(migliore, jpgPath, overwrite: true);
            return true;
        }
        finally { try { Directory.Delete(tmpDir, true); } catch { /* pulizia best-effort */ } }
    }

    private static string Tail(string s) { s = s.Trim(); return s.Length <= 600 ? s : "…" + s[^600..]; }
}
