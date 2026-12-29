using GECO.CRM.Domain.Enums;

namespace GECO.CRM.Domain.Repositories;

/// <summary>
/// Contenuto di una decisione non ancora appesa alla catena — <see cref="IAgentDecisionRepository.AppendAsync"/>
/// legge PrevHash sotto lock e costruisce l'<see cref="Entities.AgentDecision"/> internamente: il
/// chiamante non può conoscere/dichiarare PrevHash, altrimenti la serializzazione dell'append
/// non avrebbe senso.
/// </summary>
public sealed record PendingAgentDecision(
    Guid RunId,
    int SequenceNumber,
    DecisionType DecisionType,
    string Target,
    string Chosen,
    string Outcome,
    string Reasoning,
    double Confidence,
    string PlaybookVersion,
    string? AlternativesJson = null,
    string? SourcesJson = null,
    string? Assumptions = null,
    string? PromptVersion = null,
    string? TemplateVersionId = null,
    string? ModelId = null,
    Guid? SupersedesDecisionId = null,
    string InputHash = "",
    string StateBeforeHash = "",
    string StateAfterHash = "");
