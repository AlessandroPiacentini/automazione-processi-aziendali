using System.Text.RegularExpressions;

namespace GECO.Corso.Infrastructure.Video;

/// <summary>
/// Risolve il percorso di un file video/allegato garantendo che resti dentro la radice.
/// Whitelist su nome e estensione: manifest.json, SHA256SUMS e simili non si servono mai.
/// </summary>
public static partial class VideoPathGuard
{
    // "master.m3u8", "720p/index.m3u8", "720p/seg_0001.ts", "sottotitoli.vtt"
    [GeneratedRegex(@"^[A-Za-z0-9_\-]+(/[A-Za-z0-9_\-]+)?\.(m3u8|ts|vtt)$")]
    private static partial Regex FileAmmesso();

    // Cartella lezione: "2.3", "P.1"
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._\-]*$")]
    private static partial Regex CartellaAmmessa();

    public static string? RisolviVideo(string videoRoot, string? cartellaHls, string? file)
    {
        if (string.IsNullOrEmpty(cartellaHls) || string.IsNullOrEmpty(file)) return null;
        if (!CartellaAmmessa().IsMatch(cartellaHls) || cartellaHls.Contains("..")) return null;
        if (!FileAmmesso().IsMatch(file)) return null;
        return DentroLaRadice(Path.Combine(videoRoot, cartellaHls), file);
    }

    /// <summary>Poster della lezione: VideoRoot/_poster/&lt;cartella&gt;.jpg (null se la cartella non è valida).</summary>
    public static string? RisolviPoster(string videoRoot, string? cartella)
        => cartella is not null && CartellaAmmessa().IsMatch(cartella) && !cartella.Contains("..")
            ? DentroLaRadice(Path.Combine(videoRoot, "_poster"), cartella + ".jpg")
            : null;

    public static string? RisolviAllegato(string allegatiRoot, string? percorsoRelativo)
    {
        if (string.IsNullOrEmpty(percorsoRelativo)) return null;
        if (percorsoRelativo.Contains('\\') || percorsoRelativo.Contains("..") || Path.IsPathRooted(percorsoRelativo)) return null;
        return DentroLaRadice(allegatiRoot, percorsoRelativo);
    }

    private static string? DentroLaRadice(string radice, string relativo)
    {
        var radiceFull = Path.GetFullPath(radice);
        var full = Path.GetFullPath(Path.Combine(radiceFull, relativo));
        var prefisso = radiceFull.EndsWith(Path.DirectorySeparatorChar) ? radiceFull : radiceFull + Path.DirectorySeparatorChar;
        return full.StartsWith(prefisso, StringComparison.Ordinal) ? full : null;
    }

    public static string ContentType(string file) => Path.GetExtension(file).ToLowerInvariant() switch
    {
        ".m3u8" => "application/vnd.apple.mpegurl",
        ".ts" => "video/mp2t",
        ".vtt" => "text/vtt; charset=utf-8",
        _ => "application/octet-stream",
    };
}
