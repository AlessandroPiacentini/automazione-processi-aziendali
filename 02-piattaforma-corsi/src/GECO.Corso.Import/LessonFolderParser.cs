using System.Text.RegularExpressions;

namespace GECO.Corso.Import;

/// <summary>Allegato di una lezione (PDF o zip).</summary>
public sealed record AttachmentSource(string Path, string DisplayName, string DownloadName, string Slug, bool IsNotes);

/// <summary>Lezione trovata su disco. Mp4 null = lezione di soli allegati.</summary>
public sealed record LessonSource(
    string Number,
    string Title,
    string FolderPath,
    string ModuleCode,
    string ModuleTitle,
    bool ModuleAdvanced,
    string? Mp4Path,
    string? SrtPath,
    IReadOnlyList<AttachmentSource> Attachments)
{
    public string FolderName => System.IO.Path.GetFileName(FolderPath);
}

public static partial class LessonFolderParser
{
    [GeneratedRegex(@"^Modulo (\w+) - (.+?)( \(Avanzato\))?$")]
    private static partial Regex ModuleRegex();

    [GeneratedRegex(@"^([0-9A-Z]+\.\d+) - (.+)$")]
    private static partial Regex LessonRegex();

    public static IReadOnlyList<LessonSource> Scan(string sourceRoot)
    {
        var result = new List<LessonSource>();
        if (!Directory.Exists(sourceRoot)) return result;

        foreach (var moduleDir in Directory.GetDirectories(sourceRoot))
        {
            var moduleName = Path.GetFileName(moduleDir);
            if (moduleName.StartsWith('_')) continue;
            var mm = ModuleRegex().Match(moduleName);
            if (!mm.Success) continue;
            var code = mm.Groups[1].Value;
            var title = mm.Groups[2].Value;
            var advanced = mm.Groups[3].Success;

            foreach (var lessonDir in Directory.GetDirectories(moduleDir))
            {
                var lessonName = Path.GetFileName(lessonDir);
                if (lessonName.StartsWith('_')) continue;
                var lm = LessonRegex().Match(lessonName);
                if (!lm.Success) continue;
                var lesson = ParseLesson(lessonDir, lm.Groups[1].Value, lm.Groups[2].Value, code, title, advanced);
                if (lesson is not null) result.Add(lesson);
            }
        }
        result.Sort((a, b) => CompareNumbers(a.Number, b.Number));
        return result;
    }

    private static LessonSource? ParseLesson(string dir, string number, string title, string moduleCode, string moduleTitle, bool advanced)
    {
        var prefix = number + " - ";
        var files = Directory.GetFiles(dir)
            .Where(f => !Path.GetFileName(f).StartsWith('.') && !Path.GetFileName(f).StartsWith('~'))
            .OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)
            .ToList();

        var mp4s = files.Where(f => Path.GetFileName(f).StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                                    && f.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)).ToList();
        // Se ce n'è più di uno vince quello che porta il nome della cartella.
        var mp4 = mp4s.FirstOrDefault(f => string.Equals(Path.GetFileNameWithoutExtension(f), Path.GetFileName(dir), StringComparison.OrdinalIgnoreCase))
                  ?? mp4s.FirstOrDefault();

        string? srt = null;
        if (mp4 is not null)
        {
            var sameStem = Path.ChangeExtension(mp4, ".srt");
            srt = files.FirstOrDefault(f => string.Equals(f, sameStem, StringComparison.OrdinalIgnoreCase));
        }

        var attachments = new List<AttachmentSource>();
        var usedSlugs = new HashSet<string>(StringComparer.Ordinal);
        foreach (var f in files)
        {
            var ext = Path.GetExtension(f).ToLowerInvariant();
            if (ext is not (".pdf" or ".zip")) continue;
            var name = Path.GetFileName(f);
            var download = Slugifier.StripLessonPrefix(name);
            var display = Path.GetFileNameWithoutExtension(download);
            var isNotes = string.Equals(name, prefix + "Appunti.pdf", StringComparison.OrdinalIgnoreCase);
            attachments.Add(new AttachmentSource(f, display, download, UniqueSlug(Slugifier.SlugFileName(name), usedSlugs), isNotes));
        }

        // Cartella vuota: né video né allegati.
        if (mp4 is null && attachments.Count == 0) return null;

        // Gli appunti per primi, poi il resto in ordine alfabetico.
        attachments = attachments.OrderByDescending(a => a.IsNotes).ToList();
        return new LessonSource(number, title, dir, moduleCode, moduleTitle, advanced, mp4, srt, attachments);
    }

    private static string UniqueSlug(string slug, HashSet<string> used)
    {
        var candidate = slug;
        var n = 2;
        while (!used.Add(candidate))
        {
            var ext = Path.GetExtension(slug);
            candidate = Path.GetFileNameWithoutExtension(slug) + "-" + n++ + ext;
        }
        return candidate;
    }

    /// <summary>Ordine naturale: moduli numerici in ordine, poi quelli con una lettera (P, V, ...) in ordine alfabetico; poi numero lezione.</summary>
    public static int CompareNumbers(string a, string b)
    {
        var (am, al) = Split(a);
        var (bm, bl) = Split(b);
        var c = am.CompareTo(bm);
        return c != 0 ? c : al.CompareTo(bl);
    }

    private static (int module, int lesson) Split(string n)
    {
        var parts = n.Split('.');
        var module = int.TryParse(parts[0], out var m) ? m : 1000 + (parts[0].Length > 0 ? char.ToUpperInvariant(parts[0][0]) : 0);
        var lesson = parts.Length > 1 && int.TryParse(parts[1], out var l) ? l : 0;
        return (module, lesson);
    }

    /// <summary>Filtro --only: elenco separato da virgole, senza distinzione maiuscole/minuscole.</summary>
    public static HashSet<string>? ParseOnly(string? only) =>
        string.IsNullOrWhiteSpace(only)
            ? null
            : new HashSet<string>(only.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), StringComparer.OrdinalIgnoreCase);
}
