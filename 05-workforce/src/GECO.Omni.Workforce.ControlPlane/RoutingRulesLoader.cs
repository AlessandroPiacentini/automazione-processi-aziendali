using System.Text.Json.Nodes;
using GECO.Omni.Workforce.Orchestration.Gateway;
using GECO.Omni.Workforce.Registry;

namespace GECO.Omni.Workforce.ControlPlane;

/// <summary>Legge <c>routing.yaml</c> (regole per parole chiave del Router, livello 3).</summary>
public static class RoutingRulesLoader
{
    /// <summary>Legge le regole; un file mancante vuol dire nessuna regola, uno non valido è un errore (non si instrada a metà).</summary>
    /// <exception cref="FormatException">Il file esiste ma non è nella forma attesa.</exception>
    public static IReadOnlyList<RoutingRule> Load(string path)
    {
        if (!File.Exists(path))
            return [];

        JsonNode? root;
        try { root = YamlToJson.Parse(File.ReadAllText(path)); }
        catch (FormatException ex) { throw new FormatException("routing.yaml: " + ex.Message, ex); }
        if (root is not JsonObject obj || obj.Count != 1 || obj["rules"] is not JsonArray rules)
            throw new FormatException("routing.yaml: attesa una mappa con la sola chiave 'rules'.");

        var result = new List<RoutingRule>();
        for (var i = 0; i < rules.Count; i++)
        {
            if (rules[i] is not JsonObject rule || rule.Any(p => p.Key is not ("agente" or "parole")))
                throw new FormatException($"routing.yaml: la regola {i} deve avere solo 'agente' e 'parole'.");
            var agent = rule["agente"] is JsonValue a && a.TryGetValue<string>(out var id) ? id : null;
            if (agent is null || !Domain.Identifiers.IsValidAgentId(agent))
                throw new FormatException($"routing.yaml: la regola {i} ha un 'agente' mancante o malformato.");
            if (rule["parole"] is not JsonArray words || words.Count == 0 || words.Any(w => w is not JsonValue v || !v.TryGetValue<string>(out var s) || string.IsNullOrWhiteSpace(s) || s.Length < 3))
                throw new FormatException($"routing.yaml: la regola {i} deve elencare 'parole' di almeno 3 caratteri.");
            result.Add(new RoutingRule(agent, [.. words.Select(w => w!.GetValue<string>())]));
        }
        return result;
    }
}
