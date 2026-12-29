namespace GECO.Omni.Judge;

/// <summary>
/// Un giudice atomico: rubrica + soggetto + evidenze → verdetto. Implementazioni: <c>LlmJudge</c>,
/// <c>HeuristicJudge</c> (Judge.Core), <c>PanelJudge</c> (Judge.Panel).
/// </summary>
public interface IJudge
{
    /// <summary>Identità di questo judge, riportata su ogni <see cref="Verdict"/> che emette.</summary>
    JudgeIdentity Identity { get; }

    /// <summary>Emette un verdetto per il contesto di giudizio indicato.</summary>
    Task<Verdict> JudgeAsync(JudgmentContext context, CancellationToken ct = default);
}
