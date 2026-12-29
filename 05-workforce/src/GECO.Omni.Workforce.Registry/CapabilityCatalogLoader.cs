using System.Text.Json;
using System.Text.Json.Nodes;
using GECO.Omni.Workforce.Domain;

namespace GECO.Omni.Workforce.Registry;

/// <summary>
/// Legge <c>_catalogo-permessi.yaml</c> (doc 05 §1.1) nel <see cref="CapabilityCatalog"/>:
/// <code>
/// capabilities:
///   - { nome: calendar.read, rischio: basso, fonte_esterna: true }
///   - { nome: bus.notify, rischio: basso, base: true }
/// tool:
///   - { tool: "mcp__geco-calendar__create_event", capability: calendar.create_with_guests, quando: [{ campo: attendees, non_vuoto: true }] }
/// </code>
/// Qualunque campo sconosciuto o valore non valido è un errore: un catalogo letto a metà darebbe permessi che nessuno ha scritto.
/// </summary>
public static class CapabilityCatalogLoader
{
    private static readonly string[] CapabilityKeys = ["nome", "rischio", "base", "fonte_esterna"];
    private static readonly string[] ToolKeys = ["tool", "capability", "quando"];
    private static readonly string[] ConditionKeys = ["campo", "non_vuoto", "vuoto", "uguale_a", "corrisponde", "non_corrisponde", "nel_workspace"];

    /// <summary>Legge il catalogo.</summary>
    /// <exception cref="FormatException">Il file non è un catalogo valido; il messaggio elenca tutti gli errori.</exception>
    public static CapabilityCatalog Load(string yaml)
    {
        ArgumentNullException.ThrowIfNull(yaml);
        var errors = new List<string>();

        JsonNode? root;
        try
        {
            root = YamlToJson.Parse(yaml);
        }
        catch (FormatException ex)
        {
            throw new FormatException("Catalogo permessi: " + ex.Message, ex);
        }
        if (root is not JsonObject obj)
            throw new FormatException("Catalogo permessi: attesa una mappa con 'capabilities' e 'tool'.");
        foreach (var key in obj.Select(p => p.Key).Where(k => k is not ("capabilities" or "tool")))
            errors.Add($"Chiave sconosciuta nel catalogo: '{key}'.");

        var capabilities = new List<CapabilityDefinition>();
        foreach (var (item, i) in Items(obj["capabilities"], "capabilities", errors))
        {
            RejectUnknown(item, CapabilityKeys, $"capabilities[{i}]", errors);
            var name = Str(item, "nome");
            var risk = Str(item, "rischio") switch
            {
                "basso" => CapabilityRisk.Low,
                "medio" => CapabilityRisk.Medium,
                "alto" => CapabilityRisk.High,
                "critico" => CapabilityRisk.Critical,
                var other => Err(errors, $"capabilities[{i}]: rischio non valido '{other}' (basso, medio, alto, critico).", CapabilityRisk.Low),
            };
            var baseline = item["base"] is JsonValue b && b.TryGetValue<bool>(out var flag) && flag;
            var external = item["fonte_esterna"] is JsonValue ex && ex.TryGetValue<bool>(out var externalFlag) && externalFlag;
            if (name is null)
                errors.Add($"capabilities[{i}]: manca 'nome'.");
            else
                capabilities.Add(new CapabilityDefinition(name, risk, baseline, external));
        }

        var mappings = new List<ToolMapping>();
        foreach (var (item, i) in Items(obj["tool"], "tool", errors))
        {
            RejectUnknown(item, ToolKeys, $"tool[{i}]", errors);
            var tool = Str(item, "tool");
            var capability = Str(item, "capability");
            if (tool is null || capability is null)
            {
                errors.Add($"tool[{i}]: servono 'tool' e 'capability'.");
                continue;
            }

            var conditions = new List<ArgumentCondition>();
            foreach (var (cond, j) in Items(item["quando"], $"tool[{i}].quando", errors))
            {
                RejectUnknown(cond, ConditionKeys, $"tool[{i}].quando[{j}]", errors);
                var field = Str(cond, "campo");
                if (field is null) { errors.Add($"tool[{i}].quando[{j}]: manca 'campo'."); continue; }
                if (cond["non_vuoto"] is JsonValue nv && nv.TryGetValue<bool>(out var nonEmpty) && nonEmpty)
                    conditions.Add(new ArgumentCondition(field, ConditionKind.NonEmpty));
                else if (cond["vuoto"] is JsonValue ev && ev.TryGetValue<bool>(out var empty) && empty)
                    conditions.Add(new ArgumentCondition(field, ConditionKind.Empty));
                else if (Str(cond, "uguale_a") is { } eq)
                    conditions.Add(new ArgumentCondition(field, ConditionKind.Equals, eq));
                else if (Str(cond, "corrisponde") is { } rx)
                    conditions.Add(new ArgumentCondition(field, ConditionKind.Regex, rx));
                else if (Str(cond, "non_corrisponde") is { } nrx)
                    conditions.Add(new ArgumentCondition(field, ConditionKind.NotRegex, nrx));
                else if (cond["nel_workspace"] is JsonValue ws && ws.TryGetValue<bool>(out var inWs) && inWs)
                    conditions.Add(new ArgumentCondition(field, ConditionKind.InWorkspace));
                else
                    errors.Add($"tool[{i}].quando[{j}]: serve una fra 'non_vuoto', 'vuoto', 'uguale_a', 'corrisponde', 'non_corrisponde', 'nel_workspace'.");
            }
            mappings.Add(new ToolMapping(tool, capability, conditions));
        }

        if (errors.Count > 0)
            throw new FormatException("Catalogo permessi non valido:\n- " + string.Join("\n- ", errors));

        try
        {
            return new CapabilityCatalog(capabilities, mappings);
        }
        catch (ArgumentException ex)
        {
            throw new FormatException("Catalogo permessi non valido: " + ex.Message, ex);
        }
    }

    private static IEnumerable<(JsonObject Item, int Index)> Items(JsonNode? node, string where, List<string> errors)
    {
        if (node is null)
            yield break;
        if (node is not JsonArray array)
        {
            errors.Add($"'{where}' deve essere una lista.");
            yield break;
        }
        for (var i = 0; i < array.Count; i++)
        {
            if (array[i] is JsonObject o)
                yield return (o, i);
            else
                errors.Add($"{where}[{i}] deve essere una mappa.");
        }
    }

    private static void RejectUnknown(JsonObject item, string[] allowed, string where, List<string> errors)
    {
        foreach (var key in item.Select(p => p.Key).Where(k => !allowed.Contains(k, StringComparer.Ordinal)))
            errors.Add($"{where}: campo sconosciuto '{key}'.");
    }

    private static string? Str(JsonObject item, string key) =>
        item[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static T Err<T>(List<string> errors, string message, T fallback)
    {
        errors.Add(message);
        return fallback;
    }
}
