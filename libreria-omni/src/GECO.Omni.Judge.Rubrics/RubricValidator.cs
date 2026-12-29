using GECO.Omni.Judge;

namespace GECO.Omni.Judge.Rubrics;

/// <summary>
/// Valida l'albero dei criteri di una rubrica appena caricata da file: id univoci, pesi
/// positivi, gating solo su criteri foglia. Tutti gli errori trovati vengono aggregati in
/// un'unica <see cref="RubricValidationException"/> (non si ferma al primo).
/// </summary>
internal static class RubricValidator
{
    public static void Validate(Rubric rubric)
    {
        var errors = new List<string>();
        var seenIds = new HashSet<string>();

        ValidateNodes(rubric.Criteria, seenIds, errors, rubric.Title);

        if (errors.Count > 0)
            throw new RubricValidationException(errors);
    }

    private static void ValidateNodes(
        IReadOnlyList<RubricCriterion> nodes, HashSet<string> seenIds, List<string> errors, string parentPath)
    {
        foreach (var node in nodes)
        {
            var path = $"{parentPath} > {node.Title} [{node.CriterionId}]";
            var isLeaf = node.Children is not { Count: > 0 };

            if (!seenIds.Add(node.CriterionId))
                errors.Add($"CriterionId duplicato '{node.CriterionId}' (percorso: {path}).");

            if (node.Weight <= 0)
                errors.Add($"Weight non positivo ({node.Weight}) (percorso: {path}).");

            if (node.Gating && !isLeaf)
                errors.Add($"Gating impostato su un criterio non-foglia (percorso: {path}) — consentito solo sulle foglie.");

            if (!isLeaf)
                ValidateNodes(node.Children!, seenIds, errors, path);
        }
    }
}
