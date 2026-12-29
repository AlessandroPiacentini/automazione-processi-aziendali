namespace GECO.CRM.Domain.Normalization;

/// <summary>
/// Domini di posta generici/personali: mai dedotti
/// come <c>Azienda.EmailDomain</c>, anche da un'email confermata — oggi usata
/// solo dal backfill delle aziende, non da EmailPatternLearner.
/// </summary>
public static class GenericEmailDomains
{
    private static readonly HashSet<string> Domains = new(StringComparer.OrdinalIgnoreCase)
    {
        "gmail.com",
        "libero.it",
        "hotmail.com",
        "hotmail.it",
        "outlook.com",
        "outlook.it",
        "yahoo.com",
        "yahoo.it",
        "pec.it",
        "virgilio.it",
        "alice.it",
        "tiscali.it"
    };

    public static bool IsGeneric(string domain) => Domains.Contains(domain);
}
