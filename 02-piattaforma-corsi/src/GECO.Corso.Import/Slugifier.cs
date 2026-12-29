using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace GECO.Corso.Import;

/// <summary>Nomi file ASCII minuscoli separati da trattini, estensione mantenuta.</summary>
public static partial class Slugifier
{
    [GeneratedRegex(@"^[0-9A-Z]+\.\d+ - ")]
    private static partial Regex NumberPrefix();

    /// <summary>Toglie il prefisso "N.M - " dal nome file (se presente).</summary>
    public static string StripLessonPrefix(string fileName) => NumberPrefix().Replace(fileName, "");

    /// <summary>"1.3 - Progetto calcolatrice.zip" -> "progetto-calcolatrice.zip".</summary>
    public static string SlugFileName(string fileName)
    {
        var name = StripLessonPrefix(fileName);
        var ext = Path.GetExtension(name);
        var stem = Path.GetFileNameWithoutExtension(name);
        var slug = SlugText(stem);
        if (slug.Length == 0) slug = "file";
        var slugExt = SlugText(ext.TrimStart('.'));
        return slugExt.Length == 0 ? slug : slug + "." + slugExt;
    }

    public static string SlugText(string text)
    {
        var decomposed = text.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        var pendingDash = false;
        foreach (var ch in decomposed)
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (cat == UnicodeCategory.NonSpacingMark) continue; // accenti: à -> a
            var c = char.ToLowerInvariant(ch);
            if (c is >= 'a' and <= 'z' or >= '0' and <= '9')
            {
                if (pendingDash && sb.Length > 0) sb.Append('-');
                pendingDash = false;
                sb.Append(c);
            }
            else pendingDash = true;
        }
        return sb.ToString();
    }
}
