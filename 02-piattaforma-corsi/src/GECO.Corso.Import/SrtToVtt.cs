using System.Text;
using System.Text.RegularExpressions;

namespace GECO.Corso.Import;

/// <summary>Conversione sottotitoli SubRip -> WebVTT.</summary>
public static partial class SrtToVtt
{
    [GeneratedRegex(@"^\s*(\d{1,3}:\d{2}:\d{2}),(\d{3})\s*-->\s*(\d{1,3}:\d{2}:\d{2}),(\d{3})(.*)$")]
    private static partial Regex TimestampLine();

    public static string Convert(string srt)
    {
        var text = srt.TrimStart('﻿').Replace("\r\n", "\n").Replace('\r', '\n');
        var lines = text.Split('\n');
        var sb = new StringBuilder("WEBVTT\n\n");
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var m = TimestampLine().Match(line);
            if (m.Success)
            {
                sb.Append(m.Groups[1].Value).Append('.').Append(m.Groups[2].Value)
                  .Append(" --> ")
                  .Append(m.Groups[3].Value).Append('.').Append(m.Groups[4].Value)
                  .Append(m.Groups[5].Value.TrimEnd()).Append('\n');
                continue;
            }
            // Indice numerico del cue: solo se la riga dopo è un timestamp (un "42" nel testo resta).
            if (IsDigits(line) && i + 1 < lines.Length && TimestampLine().IsMatch(lines[i + 1])) continue;
            sb.Append(line.TrimEnd()).Append('\n');
        }
        // Una sola riga vuota finale.
        return sb.ToString().TrimEnd('\n') + "\n";
    }

    private static bool IsDigits(string s)
    {
        s = s.Trim();
        if (s.Length == 0) return false;
        foreach (var c in s) if (c is < '0' or > '9') return false;
        return true;
    }

    /// <summary>Scrive il vtt in UTF-8 senza BOM.</summary>
    public static void ConvertFile(string srtPath, string vttPath)
    {
        var srt = File.ReadAllText(srtPath, Encoding.UTF8);
        File.WriteAllText(vttPath, Convert(srt), new UTF8Encoding(false));
    }
}
