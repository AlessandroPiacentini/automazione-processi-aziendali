namespace GECO.Omni.Judge;

/// <summary>
/// Un criterio di giudizio all'interno di una <see cref="Rubric"/>. L'albero dei criteri
/// può annidare arbitrariamente sotto-criteri tramite <see cref="Children"/>.
/// </summary>
/// <param name="CriterionId">Path gerarchico univoco nella rubrica, es. "stability.no-crashes".</param>
/// <param name="Title">Titolo leggibile del criterio.</param>
/// <param name="Guidance">
/// Istruzioni per il judge su cosa guardare, con esempi di pass/fail. Un prefisso
/// <c>heuristic:</c> (es. <c>heuristic:regex:^FATAL</c>) marca un criterio valutabile
/// senza LLM (vedi <c>HeuristicJudge</c> in Judge.Core).
/// </param>
/// <param name="Scale">Scala di valutazione del criterio.</param>
/// <param name="Weight">Peso nell'aggregazione del verdetto complessivo. Deve essere maggiore di zero.</param>
/// <param name="Gating">Se true, un esito negativo su questo criterio forza l'outcome complessivo a Fail, indipendentemente dai pesi.</param>
/// <param name="Children">Sotto-criteri, se il criterio è una categoria composita.</param>
public sealed record RubricCriterion(
    string CriterionId,
    string Title,
    string Guidance,
    CriterionScale Scale,
    double Weight = 1.0,
    bool Gating = false,
    IReadOnlyList<RubricCriterion>? Children = null);
