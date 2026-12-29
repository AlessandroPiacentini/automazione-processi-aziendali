namespace GECO.Omni.Judge;

/// <summary>
/// Riferimento puntuale a un'evidenza (o a un suo frammento) usato per motivare un finding.
/// Le citazioni sono obbligatorie su ogni <c>CriterionFinding</c> con esito diverso da Pass.
/// </summary>
/// <param name="EvidenceId">Identificativo dell'evidenza citata.</param>
/// <param name="Fragment">Frammento puntuale del contenuto dell'evidenza (es. una riga di log), se applicabile.</param>
public sealed record EvidenceRef(string EvidenceId, string? Fragment = null);
