using GECO.Omni.Judge;

namespace GECO.Omni.Judge.Core.Pipelines.Steps;

/// <summary>
/// Step 2: carica la rubrica via <see cref="IRubricProvider"/> (versione esatta o la più recente
/// disponibile) e valida l'albero dei criteri (id univoci, pesi maggiori di zero).
/// </summary>
internal sealed class RubricResolutionStep(IRubricProvider rubricProvider) : IJudgmentPipelineStep
{
    public async Task ExecuteAsync(JudgmentPipelineContext context, CancellationToken ct)
    {
        var request = context.Request;
        var rubric = await rubricProvider.GetAsync(request.RubricId, request.RubricVersion, ct);

        if (rubric is null)
        {
            var versionSuffix = request.RubricVersion is null ? string.Empty : $" versione '{request.RubricVersion}'";
            throw new JudgeOperationException($"Rubrica '{request.RubricId}'{versionSuffix} non trovata.");
        }

        ValidateCriteriaTree(rubric.RubricId, rubric.Criteria);

        context.Rubric = rubric;
    }

    private static void ValidateCriteriaTree(string rubricId, IReadOnlyList<RubricCriterion> criteria)
    {
        var seenIds = new HashSet<string>();
        Validate(criteria);

        void Validate(IReadOnlyList<RubricCriterion> nodes)
        {
            foreach (var criterion in nodes)
            {
                if (!seenIds.Add(criterion.CriterionId))
                {
                    throw new JudgeOperationException(
                        $"Rubrica '{rubricId}': CriterionId '{criterion.CriterionId}' duplicato nell'albero dei criteri.");
                }

                if (criterion.Weight <= 0)
                {
                    throw new JudgeOperationException(
                        $"Rubrica '{rubricId}': il criterio '{criterion.CriterionId}' ha Weight non positivo ({criterion.Weight}).");
                }

                if (criterion.Children is { Count: > 0 } children)
                    Validate(children);
            }
        }
    }
}
