namespace GECO.Omni.Judge;

/// <summary>
/// Input completo per un giudizio, costruito dalla pipeline in Judge.Core e passato
/// immutabile all'<see cref="IJudge"/> risolto (singolo, euristico o panel).
/// </summary>
/// <param name="TenantId">Tenant proprietario del giudizio.</param>
/// <param name="Subject">Cosa viene giudicato.</param>
/// <param name="Rubric">Rubrica risolta da applicare.</param>
/// <param name="Evidence">Evidenze raccolte, normalizzate e già sottoposte a budgeting.</param>
/// <param name="Metadata">Metadati liberi opzionali, propagati dalla richiesta originale.</param>
/// <param name="CaseId">
/// Se il giudizio proviene da un caso persistente (<see cref="JudgmentRequest.CaseId"/>), l'identificativo
/// del caso — usato da <see cref="IDiagnosisEngine"/> per sapere dove appendere le evidenze raccolte
/// durante l'investigazione. Null per giudizi one-shot non collegati a un caso.
/// </param>
public sealed record JudgmentContext(
    string TenantId,
    JudgmentSubject Subject,
    Rubric Rubric,
    IReadOnlyList<Evidence> Evidence,
    IReadOnlyDictionary<string, string>? Metadata = null,
    string? CaseId = null);
