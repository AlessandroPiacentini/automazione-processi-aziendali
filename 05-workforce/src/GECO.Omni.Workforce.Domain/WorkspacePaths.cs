namespace GECO.Omni.Workforce.Domain;

/// <summary>Verifica che un percorso stia dentro la cartella di lavoro di un agente (regola «minimo privilegio» sul file system).</summary>
public static class WorkspacePaths
{
    /// <summary>
    /// Vero se <paramref name="path"/> (assoluto, o relativo a <paramref name="root"/>) risolve dentro <paramref name="root"/>: senza uscire con <c>..</c>,
    /// senza prefissi di dispositivo (<c>\\?\</c>, <c>\\.\</c>) e senza attraversare un link simbolico o una giunzione che punti fuori. Ogni dubbio è «no».
    /// </summary>
    public static bool IsWithin(string root, string path)
    {
        if (string.IsNullOrWhiteSpace(root) || string.IsNullOrWhiteSpace(path) || path.Contains('\0', StringComparison.Ordinal))
            return false;
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.StartsWith(@"\\.\", StringComparison.Ordinal) || path.StartsWith("//?/", StringComparison.Ordinal) || path.StartsWith("//./", StringComparison.Ordinal))
            return false;

        string rootFull, full;
        try
        {
            rootFull = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
            full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path, rootFull));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }

        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!IsInside(rootFull, full, comparison))
            return false;

        // Link simbolici: ogni componente esistente fra la radice e il percorso, se è un link, deve puntare ancora dentro la radice.
        var current = rootFull;
        var relative = full.Length == rootFull.Length ? string.Empty : full[(rootFull.Length + 1)..];
        foreach (var part in relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
        {
            if (part.Length == 0)
                continue;
            current = Path.Combine(current, part);
            FileSystemInfo info = Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);
            if (!info.Exists)
                break; // il resto non esiste ancora: nessun link da seguire
            if (info.LinkTarget is not null || info.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                FileSystemInfo? target;
                try { target = info.ResolveLinkTarget(returnFinalTarget: true); }
                catch (IOException) { return false; }
                if (target is null || !IsInside(rootFull, Path.TrimEndingDirectorySeparator(target.FullName), comparison))
                    return false;
            }
        }
        return true;
    }

    /// <summary>
    /// Il percorso <b>reale</b>: assoluto (relativo a <paramref name="baseDirectory"/>) e con ogni link simbolico o giunzione già esistente risolto fino alla destinazione.
    /// Serve a chi vede il vero file system (il relay dell'hook sul nodo) per dire al control plane dove punta davvero un percorso. <c>null</c> se non si riesce.
    /// </summary>
    public static string? Canonicalize(string path, string? baseDirectory = null)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Contains('\0', StringComparison.Ordinal))
            return null;
        try
        {
            var full = Path.GetFullPath(path, baseDirectory is null ? Directory.GetCurrentDirectory() : Path.GetFullPath(baseDirectory));
            var rootOfPath = Path.GetPathRoot(full) ?? string.Empty;
            var current = rootOfPath;
            var rest = full[rootOfPath.Length..].Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < rest.Length; i++)
            {
                current = Path.Combine(current, rest[i]);
                FileSystemInfo info = Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);
                if (!info.Exists)
                {
                    // il resto non esiste ancora: si accoda così com'è (un file da creare dentro una cartella reale)
                    return Path.TrimEndingDirectorySeparator(Path.Combine([current, .. rest[(i + 1)..]]));
                }
                if (info.LinkTarget is not null || info.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    var target = info.ResolveLinkTarget(returnFinalTarget: true);
                    if (target is null)
                        return null;
                    current = Path.TrimEndingDirectorySeparator(target.FullName);
                }
            }
            return Path.TrimEndingDirectorySeparator(current);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool IsInside(string root, string full, StringComparison comparison) =>
        full.Equals(root, comparison) || full.StartsWith(root + Path.DirectorySeparatorChar, comparison);
}
