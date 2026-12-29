using GECO.Omni.Judge;
using GECO.Omni.Judge.Core.Judges.Schema;

namespace GECO.Omni.Judge.Core.Judges;

/// <summary>
/// Verifica strutturale di un <see cref="Verdict"/> già mappato, condivisa da <c>LlmJudge</c>
/// (per decidere se ritentare) e da <c>VerdictValidationStep</c> (backstop a livello di pipeline,
/// indipendente da quale <see cref="IJudge"/> abbia prodotto il verdetto): un finding per ogni
/// criterio foglia della rubrica, citazioni presenti su ogni finding non-Pass, citazioni che
/// puntano a evidenze effettivamente presenti nel contesto.
/// </summary>
internal static class VerdictStructuralValidator
{
    /// <summary>Restituisce null se il verdetto è valido, altrimenti un messaggio d'errore descrittivo.</summary>
    public static string? Validate(Verdict verdict, Rubric rubric, IReadOnlyList<Evidence> evidence)
    {
        var leafIds = VerdictSchemaGenerator.CollectLeaves(rubric).Select(c => c.CriterionId).ToHashSet();
        var foundIds = verdict.Findings.Select(f => f.CriterionId).ToHashSet();

        var missing = leafIds.Except(foundIds).ToList();
        if (missing.Count > 0)
            return $"Findings mancanti per i criteri: {string.Join(", ", missing)}.";

        var evidenceIds = evidence.Select(e => e.EvidenceId).ToHashSet();
        foreach (var finding in verdict.Findings)
        {
            if (finding.Outcome != VerdictOutcome.Pass && finding.Citations.Count == 0)
                return $"Il criterio '{finding.CriterionId}' ha esito {finding.Outcome} ma nessuna citazione.";

            foreach (var citation in finding.Citations)
            {
                if (!evidenceIds.Contains(citation.EvidenceId))
                    return $"Il criterio '{finding.CriterionId}' cita l'evidenza inesistente '{citation.EvidenceId}'.";
            }
        }

        return null;
    }
}
