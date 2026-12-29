using System.Text.Json.Nodes;
using GECO.Omni.Judge;

namespace GECO.Omni.Judge.Core.Judges.Schema;

/// <summary>
/// Genera lo schema JSON (draft 2020-12) che vincola il verdetto LLM alla rubrica: un entry per
/// criterio foglia (incluse le foglie annidate sotto categorie), con l'enum <c>outcome</c>
/// vincolato alla <see cref="CriterionScale"/> del criterio. I nodi con <see cref="RubricCriterion.Children"/>
/// sono puramente organizzativi (raggruppano criteri figli) e non producono un finding proprio.
/// </summary>
internal static class VerdictSchemaGenerator
{
    /// <summary>Genera lo schema JSON come stringa, pronto per <c>AiResponseFormat.JsonSchema</c>.</summary>
    public static string Generate(Rubric rubric)
    {
        var leaves = new List<RubricCriterion>();
        CollectLeaves(rubric.Criteria, leaves);

        var findingProperties = new JsonObject();
        var findingRequired = new JsonArray();
        foreach (var leaf in leaves)
        {
            findingProperties[leaf.CriterionId] = BuildFindingSchema(leaf);
            findingRequired.Add(leaf.CriterionId);
        }

        var schema = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["summary"] = new JsonObject { ["type"] = "string" },
                ["findings"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = findingProperties,
                    ["required"] = findingRequired,
                    ["additionalProperties"] = false,
                },
            },
            ["required"] = new JsonArray("summary", "findings"),
            ["additionalProperties"] = false,
        };

        return schema.ToJsonString();
    }

    /// <summary>Restituisce, in ordine di visita, i soli criteri foglia (senza <see cref="RubricCriterion.Children"/>).</summary>
    public static IReadOnlyList<RubricCriterion> CollectLeaves(Rubric rubric)
    {
        var leaves = new List<RubricCriterion>();
        CollectLeaves(rubric.Criteria, leaves);
        return leaves;
    }

    private static void CollectLeaves(IReadOnlyList<RubricCriterion> criteria, List<RubricCriterion> leaves)
    {
        foreach (var criterion in criteria)
        {
            if (criterion.Children is { Count: > 0 } children)
                CollectLeaves(children, leaves);
            else
                leaves.Add(criterion);
        }
    }

    private static JsonObject BuildFindingSchema(RubricCriterion criterion)
    {
        var (min, max) = ScaleBounds(criterion.Scale);

        return new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["outcome"] = new JsonObject
                {
                    ["type"] = "string",
                    ["enum"] = new JsonArray([.. AllowedOutcomes(criterion.Scale).Select(o => (JsonNode)o)]),
                },
                ["rawScore"] = new JsonObject
                {
                    ["type"] = "number",
                    ["minimum"] = min,
                    ["maximum"] = max,
                },
                ["confidence"] = new JsonObject { ["type"] = "number", ["minimum"] = 0, ["maximum"] = 1 },
                ["severity"] = new JsonObject
                {
                    ["type"] = "string",
                    ["enum"] = new JsonArray("Info", "Warning", "Error", "Critical"),
                },
                ["rationale"] = new JsonObject { ["type"] = "string" },
                ["citations"] = new JsonObject
                {
                    ["type"] = "array",
                    ["items"] = new JsonObject
                    {
                        ["type"] = "object",
                        ["properties"] = new JsonObject
                        {
                            ["evidenceId"] = new JsonObject { ["type"] = "string" },
                            ["fragment"] = new JsonObject { ["type"] = new JsonArray("string", "null") },
                        },
                        ["required"] = new JsonArray("evidenceId", "fragment"),
                        ["additionalProperties"] = false,
                    },
                },
            },
            ["required"] = new JsonArray("outcome", "rawScore", "confidence", "severity", "rationale", "citations"),
            ["additionalProperties"] = false,
        };
    }

    private static (double Min, double Max) ScaleBounds(CriterionScale scale) => scale switch
    {
        CriterionScale.Binary => (0, 1),
        CriterionScale.Likert5 => (1, 5),
        CriterionScale.Score0To100 => (0, 100),
        CriterionScale.Severity => (0, 3),
        _ => throw new ArgumentOutOfRangeException(nameof(scale), scale, "Scala criterio non riconosciuta."),
    };

    // Binary non ammette Partial: un criterio pass/fail non ha una nozione di soddisfazione parziale.
    private static string[] AllowedOutcomes(CriterionScale scale) => scale == CriterionScale.Binary
        ? ["Pass", "Fail", "Inconclusive"]
        : ["Pass", "Fail", "Partial", "Inconclusive"];
}
