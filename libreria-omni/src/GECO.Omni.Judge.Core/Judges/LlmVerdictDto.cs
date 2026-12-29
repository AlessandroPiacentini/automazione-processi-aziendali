using GECO.Omni.Judge;

namespace GECO.Omni.Judge.Core.Judges;

/// <summary>Forma grezza del verdetto restituito dal judge LLM, prima della normalizzazione scala e dell'aggregazione.</summary>
/// <param name="Summary">Motivazione complessiva leggibile, scritta dal judge.</param>
/// <param name="Findings">Un finding per criterio foglia, chiave = <see cref="RubricCriterion.CriterionId"/>.</param>
internal sealed record LlmVerdictDto(string Summary, Dictionary<string, LlmFindingDto> Findings);

/// <summary>Finding grezzo per un singolo criterio: <see cref="RawScore"/> è nella scala nativa del criterio, non normalizzato.</summary>
internal sealed record LlmFindingDto(
    VerdictOutcome Outcome,
    double RawScore,
    double Confidence,
    EvidenceSeverity Severity,
    string Rationale,
    List<LlmCitationDto> Citations);

/// <summary>Citazione grezza di un'evidenza a supporto di un finding.</summary>
internal sealed record LlmCitationDto(string EvidenceId, string? Fragment);
