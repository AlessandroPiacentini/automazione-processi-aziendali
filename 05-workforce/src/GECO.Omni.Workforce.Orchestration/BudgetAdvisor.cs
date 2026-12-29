using System.Globalization;

namespace GECO.Omni.Workforce.Orchestration;

/// <summary>La raccomandazione sul budget giornaliero di un agente.</summary>
/// <param name="AgentId">Agente.</param>
/// <param name="Current">Budget attuale (token/giorno).</param>
/// <param name="Recommended">Budget consigliato, o <c>null</c> se i dati non bastano.</param>
/// <param name="DaysObserved">Giorni con consumi osservati.</param>
/// <param name="P95">95° percentile dei consumi giornalieri.</param>
/// <param name="Verdict">Cosa dice, in italiano.</param>
public sealed record BudgetRecommendation(string AgentId, long Current, long? Recommended, int DaysObserved, long P95, string Verdict);

/// <summary>
/// Calibra i budget giornalieri sull'uso REALE (doc 10 §2, ciclo C5 del doc 11): consigliato = 95° percentile dei giorni osservati × 1,5 (margine per un giorno fuori dal normale), arrotondato
/// ai 10.000 token e mai sotto 50.000. Con meno di <see cref="MinDays"/> giorni di storia <b>non consiglia nulla</b>: calibrare su due giornate di prova darebbe un numero inventato.
/// È un consiglio al CEO: il budget lo cambia lui (ORG-6/ORG-7), mai l'agente.
/// </summary>
public static class BudgetAdvisor
{
    /// <summary>Giorni minimi di storia per consigliare.</summary>
    public const int MinDays = 5;

    /// <summary>Margine sul 95° percentile.</summary>
    public const double Margin = 1.5;

    /// <summary>Budget minimo consigliabile.</summary>
    public const long Floor = 50_000;

    /// <summary>Calcola la raccomandazione per un agente dai consumi giornalieri (solo giorni con consumo).</summary>
    public static BudgetRecommendation Recommend(string agentId, long current, IReadOnlyList<long> dailyTokens)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentId);
        ArgumentNullException.ThrowIfNull(dailyTokens);
        var days = dailyTokens.Where(t => t > 0).Order().ToArray();
        if (days.Length < MinDays)
            return new BudgetRecommendation(agentId, current, null, days.Length, days.Length == 0 ? 0 : Percentile(days, 0.95),
                $"dati insufficienti ({days.Length} giorni su {MinDays.ToString(CultureInfo.InvariantCulture)} necessari): il budget resta {Kilo(current)}");

        var p95 = Percentile(days, 0.95);
        var recommended = Math.Max(Floor, (long)Math.Ceiling(p95 * Margin / 10_000.0) * 10_000);
        string verdict;
        if (p95 > current * 0.8)
            verdict = $"troppo stretto: nel 5% dei giorni si usa più dell'80% di {Kilo(current)} (rischio di blocco)";
        else if (current > recommended * 4)
            verdict = $"troppo largo: {Kilo(current)} è più di 4 volte il necessario";
        else
            verdict = "adeguato";
        return new BudgetRecommendation(agentId, current, recommended, days.Length, p95, verdict);
    }

    /// <summary>Il percentile (interpolazione lineare) di una sequenza ordinata.</summary>
    internal static long Percentile(IReadOnlyList<long> sorted, double p)
    {
        if (sorted.Count == 0)
            return 0;
        var position = (sorted.Count - 1) * p;
        var lower = (int)Math.Floor(position);
        var upper = (int)Math.Ceiling(position);
        return (long)Math.Round(sorted[lower] + (sorted[upper] - sorted[lower]) * (position - lower));
    }

    private static string Kilo(long tokens) => tokens >= 1000 ? (tokens / 1000.0).ToString("0.#", CultureInfo.InvariantCulture) + "k" : tokens.ToString(CultureInfo.InvariantCulture);
}
