using GECO.Omni.Judge;
using GECO.Omni.Judge.Core.Judges.Schema;

namespace GECO.Omni.Judge.Core.Judges;

/// <summary>
/// Mappa un <see cref="LlmVerdictDto"/> grezzo in un <see cref="Verdict"/> completo: normalizza
/// ogni punteggio grezzo nella propria scala (<see cref="ScaleNormalizer"/>), poi delega
/// l'aggregazione (media pesata + regola di gating) a <see cref="VerdictAggregator"/>.
/// </summary>
internal static class LlmVerdictMapper
{
    /// <summary>
    /// Prova a mappare il DTO in un verdetto. Restituisce false con <paramref name="error"/> valorizzato
    /// se manca il finding di uno o più criteri foglia della rubrica.
    /// </summary>
    public static bool TryMap(
        LlmVerdictDto dto,
        JudgmentContext context,
        JudgeIdentity judge,
        DateTimeOffset issuedAt,
        out Verdict? verdict,
        out string? error)
    {
        var leaves = VerdictSchemaGenerator.CollectLeaves(context.Rubric);

        // Difesa in profondità: `dto.Findings` è
        // un tipo reference non-nullable sul record, ma nulla impedisce a System.Text.Json di
        // lasciarlo `null` se la risposta del modello omette "findings" — mai fidarsi della forma di
        // un output LLM anche quando un JSON schema strict dovrebbe garantirla (trovato dopo un
        // NullReferenceException reale qui, causato da `ChatCompletionsClient` che non applicava affatto
        // lo schema — bug distinto, corretto a parte — ma un provider/modello può comunque produrre
        // output non conforme anche con lo schema applicato correttamente).
        if (dto.Findings is null)
        {
            verdict = null;
            error = $"Findings mancanti per i criteri: {string.Join(", ", leaves.Select(l => l.CriterionId))}.";
            return false;
        }

        var missing = leaves.Select(l => l.CriterionId).Where(id => !dto.Findings.ContainsKey(id)).ToList();
        if (missing.Count > 0)
        {
            verdict = null;
            error = $"Findings mancanti per i criteri: {string.Join(", ", missing)}.";
            return false;
        }

        var findings = new List<CriterionFinding>(leaves.Count);
        foreach (var leaf in leaves)
        {
            var raw = dto.Findings[leaf.CriterionId];
            var normalizedScore = ScaleNormalizer.Normalize(leaf.Scale, raw.RawScore);

            findings.Add(new CriterionFinding(
                leaf.CriterionId,
                raw.Outcome,
                normalizedScore,
                raw.Confidence,
                raw.Severity,
                raw.Rationale,
                [.. raw.Citations.Select(c => new EvidenceRef(c.EvidenceId, c.Fragment))]));
        }

        var (outcome, overallScore, overallConfidence) = VerdictAggregator.Aggregate(context.Rubric, findings);

        verdict = new Verdict(
            VerdictId: Guid.NewGuid().ToString("N"),
            TenantId: context.TenantId,
            Subject: context.Subject,
            RubricId: context.Rubric.RubricId,
            RubricVersion: context.Rubric.Version,
            Outcome: outcome,
            OverallScore: overallScore,
            Confidence: overallConfidence,
            Findings: findings,
            Summary: dto.Summary,
            Judge: judge,
            IssuedAt: issuedAt);
        error = null;
        return true;
    }
}
