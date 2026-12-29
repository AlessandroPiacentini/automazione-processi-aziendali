namespace GECO.Omni.Judge;

/// <summary>
/// Esito strutturato di un giudizio: non un singolo pass/fail, ma findings per criterio con
/// score, confidenza, severità, motivazione e citazioni delle evidenze che li giustificano.
/// </summary>
/// <param name="VerdictId">Identificativo univoco (tipicamente un ULID).</param>
/// <param name="TenantId">Tenant proprietario del verdetto. Sempre presente (multi-tenancy by design).</param>
/// <param name="Subject">Cosa è stato giudicato.</param>
/// <param name="RubricId">Identificativo della rubrica usata.</param>
/// <param name="RubricVersion">Versione della rubrica usata, per confronti storici stabili.</param>
/// <param name="Outcome">Esito complessivo, aggregato dai findings.</param>
/// <param name="OverallScore">Punteggio complessivo normalizzato in [0,1], pesato sui criteri.</param>
/// <param name="Confidence">Autovalutazione del judge sulla propria confidenza, in [0,1] (calibrata nel tempo).</param>
/// <param name="Findings">Findings per criterio.</param>
/// <param name="Summary">Motivazione complessiva, leggibile.</param>
/// <param name="Judge">Chi ha emesso il verdetto.</param>
/// <param name="IssuedAt">Istante di emissione del verdetto.</param>
/// <param name="CaseId">Correlazione con un <c>JudgmentCase</c> aperto, se applicabile.</param>
/// <param name="SourceRunId">Correlazione con un run agente, se applicabile.</param>
/// <param name="PanelMemberVerdictIds">
/// Se il verdetto è stato prodotto da un <c>PanelJudge</c> (multi-judge, §8): id dei verdetti
/// individuali dei membri del panel che hanno contribuito all'aggregazione. Null per verdetti
/// non prodotti da un panel.
/// </param>
public sealed record Verdict(
    string VerdictId,
    string TenantId,
    JudgmentSubject Subject,
    string RubricId,
    string RubricVersion,
    VerdictOutcome Outcome,
    double OverallScore,
    double Confidence,
    IReadOnlyList<CriterionFinding> Findings,
    string Summary,
    JudgeIdentity Judge,
    DateTimeOffset IssuedAt,
    string? CaseId = null,
    string? SourceRunId = null,
    IReadOnlyList<string>? PanelMemberVerdictIds = null);
