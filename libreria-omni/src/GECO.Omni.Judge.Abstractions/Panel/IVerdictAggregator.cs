namespace GECO.Omni.Judge;

/// <summary>
/// Aggrega i verdetti individuali di più judge (membri di un <c>PanelJudge</c>, Judge.Panel, §8)
/// in un unico verdetto rappresentativo del panel.
/// </summary>
public interface IVerdictAggregator
{
    /// <summary>Nome della strategia (es. "majority-vote", "worst-case", "weighted-average"), per config/log.</summary>
    string StrategyName { get; }

    /// <summary>
    /// Aggrega <paramref name="verdicts"/> (già filtrati per quorum: nessun elemento in fallimento)
    /// secondo la rubrica indicata. Il verdetto risultante non porta ancora <c>VerdictId</c>/<c>IssuedAt</c>/<c>Judge</c>
    /// definitivi: <c>PanelJudge</c> li completa dopo l'aggregazione.
    /// </summary>
    Verdict Aggregate(IReadOnlyList<Verdict> verdicts, Rubric rubric);
}
