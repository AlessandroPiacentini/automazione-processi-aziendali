using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Validation;

namespace GECO.CRM.Domain.Entities;

/// <summary>
/// Una decisione presa da un agente, append-only e a catena di hash.
/// Nessun setter pubblico, nessun metodo di modifica: una decisione sbagliata si corregge con una
/// nuova <see cref="Entities.AgentDecision"/> di tipo <see cref="DecisionType.Correction"/> che la
/// referenzia via <see cref="SupersedesDecisionId"/>, mai riscrivendola.
/// </summary>
public class AgentDecision
{
    public static readonly string[] ValidOutcomes = ["Applied", "Rejected", "Deferred"];

    public Guid Id { get; private set; }
    public Guid RunId { get; private set; }
    public int SequenceNumber { get; private set; }

    // — CHE COSA —
    public DecisionType DecisionType { get; private set; }
    public string Target { get; private set; } = string.Empty;
    public string Chosen { get; private set; } = string.Empty;
    /// <summary>Applied | Rejected | Deferred — l'esito della decisione stessa, non della sua eventuale correzione.</summary>
    public string Outcome { get; private set; } = string.Empty;
    /// <summary>Valorizzato solo quando DecisionType = Correction; eredita il Target della decisione corretta.</summary>
    public Guid? SupersedesDecisionId { get; private set; }

    // — PERCHÉ —
    public string Reasoning { get; private set; } = string.Empty;
    public string? AlternativesJson { get; private set; }
    public string? SourcesJson { get; private set; }
    public double Confidence { get; private set; }
    public string? Assumptions { get; private set; }

    // — CON CHE COSA —
    public string PlaybookVersion { get; private set; } = string.Empty;
    public string? PromptVersion { get; private set; }
    public string? TemplateVersionId { get; private set; }
    public string? ModelId { get; private set; }

    // — CATENA DI INTEGRITÀ —
    public string InputHash { get; private set; } = string.Empty;
    public string StateBeforeHash { get; private set; } = string.Empty;
    public string StateAfterHash { get; private set; } = string.Empty;
    public string PrevHash { get; private set; } = string.Empty;
    public string Hash { get; private set; } = string.Empty;

    public DateTime Timestamp { get; private set; }

    private AgentDecision()
    {
    }

    /// <summary>
    /// L'hash si calcola qui, non lo passa il chiamante: garantisce che sia sempre coerente col
    /// contenuto effettivo dell'istanza. <paramref name="prevHash"/> va letto sotto lock da chi
    /// orchestra l'append (vedi IAgentDecisionRepository.AppendAsync) — qui si assume corretto.
    /// </summary>
    public static AgentDecision Create(
        Guid runId, int sequenceNumber, DecisionType decisionType, string target, string chosen, string outcome,
        string reasoning, double confidence, string playbookVersion, string prevHash,
        string? alternativesJson = null, string? sourcesJson = null, string? assumptions = null,
        string? promptVersion = null, string? templateVersionId = null, string? modelId = null,
        Guid? supersedesDecisionId = null,
        string inputHash = "", string stateBeforeHash = "", string stateAfterHash = "")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(target);
        ArgumentException.ThrowIfNullOrWhiteSpace(chosen);
        ArgumentException.ThrowIfNullOrWhiteSpace(reasoning);
        ArgumentException.ThrowIfNullOrWhiteSpace(playbookVersion);
        ArgumentNullException.ThrowIfNull(prevHash);

        if (!ValidOutcomes.Contains(outcome))
        {
            throw new ArgumentOutOfRangeException(nameof(outcome), outcome, "outcome deve essere Applied, Rejected o Deferred.");
        }
        if (confidence is < 0 or > 1)
        {
            throw new ArgumentOutOfRangeException(nameof(confidence), confidence, "confidence deve essere tra 0 e 1.");
        }
        if (decisionType == DecisionType.Correction && supersedesDecisionId is null)
        {
            throw new ArgumentException("Una decisione Correction deve referenziare la decisione corretta.", nameof(supersedesDecisionId));
        }
        if (decisionType != DecisionType.Correction && supersedesDecisionId is not null)
        {
            throw new ArgumentException("supersedesDecisionId è valido solo per DecisionType.Correction.", nameof(supersedesDecisionId));
        }

        var timestamp = DateTime.UtcNow;
        var hash = DecisionHasher.ComputeHash(
            prevHash, timestamp, decisionType.ToString(), target, chosen, reasoning,
            alternativesJson, sourcesJson, assumptions, confidence, playbookVersion,
            inputHash, stateBeforeHash, stateAfterHash);

        return new AgentDecision
        {
            Id = Guid.NewGuid(),
            RunId = runId,
            SequenceNumber = sequenceNumber,
            DecisionType = decisionType,
            Target = target,
            Chosen = chosen,
            Outcome = outcome,
            SupersedesDecisionId = supersedesDecisionId,
            Reasoning = reasoning,
            AlternativesJson = alternativesJson,
            SourcesJson = sourcesJson,
            Confidence = confidence,
            Assumptions = assumptions,
            PlaybookVersion = playbookVersion,
            PromptVersion = promptVersion,
            TemplateVersionId = templateVersionId,
            ModelId = modelId,
            InputHash = inputHash,
            StateBeforeHash = stateBeforeHash,
            StateAfterHash = stateAfterHash,
            PrevHash = prevHash,
            Hash = hash,
            Timestamp = timestamp
        };
    }
}
