using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace GECO.CRM.Domain.Validation;

/// <summary>
/// G11: normalizza (minuscolo, accenti/punteggiatura rimossi, spazi collassati) e cerca una
/// corrispondenza — logica pura, nessun accesso a dati, per lo stesso motivo di
/// <see cref="PlaybookValidator"/>. Usata dal Worker prima dell'invio:
/// un solo posto che decide cosa "combacia".
/// </summary>
public static partial class PhraseChecker
{
    /// <summary>Restituisce la prima frase vietata trovata nel testo, o null se nessuna combacia.</summary>
    public static string? FindMatch(string text, IEnumerable<string> forbiddenPhrases)
    {
        var normalizedText = Normalize(text);
        foreach (var phrase in forbiddenPhrases)
        {
            var normalizedPhrase = Normalize(phrase);
            if (normalizedPhrase.Length > 0 && normalizedText.Contains(normalizedPhrase, StringComparison.Ordinal))
            {
                return phrase;
            }
        }
        return null;
    }

    public static string Normalize(string text)
    {
        var decomposed = text.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                continue; // rimuove i segni diacritici scomposti (accenti)
            }
            if (char.IsPunctuation(c))
            {
                continue; // include l'apostrofo — "l'avete"/"l avete" devono normalizzare uguale
            }
            sb.Append(c);
        }
        return CollapseSpacesRegex().Replace(sb.ToString(), " ").Trim();
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex CollapseSpacesRegex();
}
