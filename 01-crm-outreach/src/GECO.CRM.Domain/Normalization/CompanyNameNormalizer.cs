using System.Text.RegularExpressions;

namespace GECO.CRM.Domain.Normalization;

/// <summary>
/// Normalizzazione unica e condivisa del nome azienda:
/// usata sia da <see cref="Entities.Azienda.NameNormalized"/> sia da
/// GECO.CRM.Infrastructure.Seeding.ContactDeduplicationService — due normalizzazioni diverse sullo
/// stesso concetto sono un bug che aspetta.
/// </summary>
public static partial class CompanyNameNormalizer
{
    private static readonly HashSet<string> LegalForms = new(StringComparer.Ordinal)
    {
        "srl", "srls", "spa", "snc", "sas", "società", "societa"
    };

    public static string Normalize(string? company)
    {
        if (string.IsNullOrWhiteSpace(company))
        {
            return string.Empty;
        }

        // I punti si rimuovono per primi e senza spazio: "S.r.l." diventa "Srl", non "S r l" — così
        // resta un'unica parola confrontabile con la forma societaria scritta senza punteggiatura.
        var value = company.Replace(".", string.Empty).Trim().ToLowerInvariant();
        value = NonAlphaNumericRegex().Replace(value, " ");

        var words = value
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => !LegalForms.Contains(w));

        return string.Join(' ', words).Trim();
    }

    [GeneratedRegex(@"[^\p{L}\p{Nd}\s]")]
    private static partial Regex NonAlphaNumericRegex();
}
