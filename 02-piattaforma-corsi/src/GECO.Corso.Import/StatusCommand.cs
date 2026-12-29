using System.Text;

namespace GECO.Corso.Import;

/// <summary>Tabella: lezioni su disco (sorgente) contro convertite contro caricate. Solo lettura, nessun processo esterno.</summary>
public static class StatusCommand
{
    public static IReadOnlyList<string> Build(string source, string outDir)
    {
        var lessons = LessonFolderParser.Scan(source);
        var convState = Converter.LoadState(outDir);
        var upState = Uploader.LoadState(outDir);

        var rows = new List<string[]> { new[] { "Lezione", "Titolo", "Sorgente", "Convertita", "Caricata" } };
        foreach (var l in lessons)
        {
            var src = l.Mp4Path is null ? "solo allegati" : (l.SrtPath is null ? "video" : "video+srt") + (l.Attachments.Count > 0 ? $"+{l.Attachments.Count} all." : "");

            var dir = Path.Combine(outDir, l.Number);
            var manifestOk = File.Exists(Path.Combine(dir, "manifest.json"));
            string conv;
            if (!manifestOk) conv = "no";
            else if (!convState.TryGetValue(l.Number, out var cs)) conv = "si (stato assente)";
            else
            {
                var changed = l.Mp4Path is not null && (new FileInfo(l.Mp4Path).Length != cs.SourceSize
                                                         || new FileInfo(l.Mp4Path).LastWriteTimeUtc.Ticks != cs.SourceMtimeTicks);
                if (!changed && l.SrtPath is not null && Hashing.Sha256File(l.SrtPath) != cs.SrtSha256) changed = true;
                conv = changed ? "da rifare" : "si";
            }

            string up;
            var sums = Path.Combine(dir, "SHA256SUMS");
            if (!manifestOk || !File.Exists(sums)) up = "no";
            else if (!upState.TryGetValue(l.Number, out var us)) up = "no";
            else up = us.Fingerprint == Hashing.Sha256Text(File.ReadAllText(sums)) ? "si" : "da aggiornare";

            rows.Add([l.Number, l.Title, src, conv, up]);
        }

        var widths = Enumerable.Range(0, 5).Select(c => rows.Max(r => r[c].Length)).ToArray();
        var lines = new List<string>();
        foreach (var r in rows)
        {
            var sb = new StringBuilder();
            for (var c = 0; c < 5; c++) sb.Append(r[c].PadRight(widths[c] + 2));
            lines.Add(sb.ToString().TrimEnd());
        }
        lines.Insert(1, new string('-', lines[0].Length));
        lines.Add("");
        lines.Add($"Lezioni: {lessons.Count} - convertite: {rows.Skip(1).Count(r => r[3] == "si")} - caricate: {rows.Skip(1).Count(r => r[4] == "si")}");
        return lines;
    }
}
