using System.Globalization;
using System.Text;
using GECO.CRM.Domain.Enums;

namespace GECO.CRM.Domain.EmailPatterns;

/// <summary>
/// Logica pura (nessuna dipendenza da repository/DB, riusata identica da
/// <c>EmailPatternLearner</c> e <c>EmailDeducer</c> in Infrastructure): riconosce quale forma di
/// parte-locale un'email confermata usa data nome e cognome, e il percorso inverso (deduzione).
/// </summary>
public static class EmailPatternMatcher
{
    /// <summary>Sotto questa soglia di campioni concordi un pattern non è dichiarato — è rumore, non un segnale.</summary>
    public const int MinAgreeingSamples = 2;

    /// <summary>
    /// Riconosce quale pattern produce esattamente <paramref name="localPart"/> per questo nome — o
    /// null se nessuno dei 6 pattern corrisponde (nome monoparola, parte locale non riconducibile).
    /// </summary>
    public static EmailPatternType? Detect(string fullName, string localPart)
    {
        var (nome, cognome) = SplitFullName(fullName);
        if (nome.Length == 0 || cognome.Length == 0)
        {
            return null;
        }

        var local = NormalizeCandidateLocalPart(localPart);

        if (local == $"{nome}.{cognome}") return EmailPatternType.NomePuntoCognome;
        if (local == $"{nome}{cognome}") return EmailPatternType.NomeCognome;
        if (local == $"{cognome}{nome}") return EmailPatternType.CognomeNome;
        if (local == $"{nome[0]}{cognome}") return EmailPatternType.NCognome;
        if (local == $"{nome[0]}{cognome[0]}") return EmailPatternType.Iniziali;
        if (local == nome) return EmailPatternType.Nome;

        return null;
    }

    /// <summary>Percorso inverso di <see cref="Detect"/> — null se il nome non ha nome+cognome distinguibili.</summary>
    public static string? Deduce(string fullName, EmailPatternType pattern)
    {
        var (nome, cognome) = SplitFullName(fullName);
        if (nome.Length == 0 || cognome.Length == 0)
        {
            return null;
        }

        return pattern switch
        {
            EmailPatternType.NomePuntoCognome => $"{nome}.{cognome}",
            EmailPatternType.NomeCognome => $"{nome}{cognome}",
            EmailPatternType.CognomeNome => $"{cognome}{nome}",
            EmailPatternType.NCognome => $"{nome[0]}{cognome}",
            EmailPatternType.Iniziali => $"{nome[0]}{cognome[0]}",
            EmailPatternType.Nome => nome,
            _ => null
        };
    }

    /// <summary>
    /// Consenso su un dominio: tutti i pattern rilevati devono concordare (unanimità, non maggioranza —
    /// coerente con i criteri di accettazione letterali, che parlano solo di "concordano"/"discordano",
    /// mai di un quorum parziale) e devono essere almeno <see cref="MinAgreeingSamples"/>. La confidenza
    /// cresce linearmente col numero di campioni concordi, satura a 1.0 da 5 in su — scelta
    /// esplicita, non una formula standard.
    /// </summary>
    public static (EmailPatternType Pattern, double Confidence) DetermineConsensus(IReadOnlyList<EmailPatternType> detectedPatterns)
    {
        var distinct = detectedPatterns.Distinct().ToList();
        if (distinct.Count == 1 && detectedPatterns.Count >= MinAgreeingSamples)
        {
            return (distinct[0], Math.Min(1.0, detectedPatterns.Count / 5.0));
        }

        return (EmailPatternType.Sconosciuto, 0.0);
    }

    /// <summary>
    /// Nome = primo token; Cognome = tutti i token successivi concatenati (gestisce cognomi doppi come
    /// "De Luca" → "deluca"). Un nome monoparola (senza spazi) restituisce Cognome vuoto: nessun pattern
    /// può essere dedotto senza un cognome.
    /// </summary>
    private static (string Nome, string Cognome) SplitFullName(string fullName)
    {
        var parts = fullName.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 2)
        {
            return (string.Empty, string.Empty);
        }

        var nome = NormalizeToAsciiLocalPart(parts[0]);
        var cognome = NormalizeToAsciiLocalPart(string.Join(' ', parts[1..]));
        return (nome, cognome);
    }

    /// <summary>
    /// Lowercase → decomposizione NFD → rimozione accenti → solo lettere/cifre (spazi, apostrofi,
    /// trattini, punti scartati) — stessa tecnica di <c>PhraseChecker.Normalize</c>, qui
    /// specializzata per nome/cognome: un nome non contiene mai un punto separatore, quindi va
    /// rimosso come qualunque altra punteggiatura.
    /// </summary>
    public static string NormalizeToAsciiLocalPart(string value)
    {
        var decomposed = value.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }
            if (char.IsLetterOrDigit(c))
            {
                sb.Append(char.ToLowerInvariant(c));
            }
        }
        return sb.ToString();
    }

    /// <summary>
    /// Come <see cref="NormalizeToAsciiLocalPart"/> ma **preserva il punto**: a differenza di un
    /// nome/cognome, la parte locale di un'email candidata può legittimamente contenerne uno
    /// (il pattern NomePuntoCognome esiste apposta) — normalizzarlo via la stessa funzione che lo
    /// scarta renderebbe quel pattern impossibile da riconoscere per costruzione (bug reale trovato
    /// nei test: "mario.rossi" si normalizzava a "mariorossi", indistinguibile da NomeCognome).
    /// </summary>
    private static string NormalizeCandidateLocalPart(string value)
    {
        var decomposed = value.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }
            if (char.IsLetterOrDigit(c) || c == '.')
            {
                sb.Append(char.ToLowerInvariant(c));
            }
        }
        return sb.ToString();
    }
}
