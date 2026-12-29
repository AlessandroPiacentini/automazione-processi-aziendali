using GECO.CRM.Domain.Enums;

namespace GECO.CRM.Infrastructure.Mailing;

/// <summary>
/// Euristica best-effort per classificare il sentiment di una risposta (DM o email) da parole chiave —
/// usata sia dal backfill una-tantum sia in ingresso dal Worker. Sempre sovrascrivibile a
/// mano: non è mai l'unica fonte di verità, solo un suggerimento di partenza.
/// </summary>
public static class ReplyOutcomeClassifier
{
    private static readonly string[] NonRecapitabileKeywords =
        ["non è più attivo", "non piu attivo", "non lavora più", "non lavora piu", "account disabilitato", "questo indirizzo non è più", "no longer works", "no longer with"];

    private static readonly string[] PositivaKeywords =
        ["demo", "incontro", "approfondire", "prova", "chiamata", "call", "interessante", "interessati"];

    private static readonly string[] ReferralKeywords =
        ["gira a", "contatta invece", "referral", "collega mio", "chi di competenza", "persona giusta"];

    private static readonly string[] NegativaKeywords =
        ["non interessa", "non siamo interessati", "no grazie", "non ci serve", "non interessati", "rimuovi", "cancellami"];

    /// <summary>Testo vuoto/assente → nessuna classificazione possibile (null, non un default arbitrario).</summary>
    public static ActivityOutcome? Classify(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var lower = text.ToLowerInvariant();

        if (ContainsAny(lower, NonRecapitabileKeywords)) return ActivityOutcome.NonRecapitabile;
        if (ContainsAny(lower, ReferralKeywords)) return ActivityOutcome.Referral;
        if (ContainsAny(lower, NegativaKeywords)) return ActivityOutcome.Negativa;
        if (ContainsAny(lower, PositivaKeywords)) return ActivityOutcome.Positiva;

        return ActivityOutcome.Neutra;
    }

    private static bool ContainsAny(string haystack, string[] needles) =>
        needles.Any(haystack.Contains);
}
