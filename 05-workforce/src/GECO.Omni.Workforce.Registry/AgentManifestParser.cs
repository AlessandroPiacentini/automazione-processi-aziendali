using GECO.Omni.Workforce.Domain;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Json.Schema;

namespace GECO.Omni.Workforce.Registry;

/// <summary>Esito della lettura di un manifest: o il manifest, o gli errori (mai entrambi).</summary>
/// <param name="Manifest">Il manifest, se valido.</param>
/// <param name="Errors">Gli errori, se non valido.</param>
public sealed record ManifestParseResult(AgentManifest? Manifest, IReadOnlyList<string> Errors)
{
    /// <summary>Vero se il manifest è valido.</summary>
    public bool IsValid => Manifest is not null;
}

/// <summary>
/// Legge un manifest YAML: tipi corretti (<see cref="YamlToJson"/>), poi validazione con lo <b>schema ufficiale</b>
/// (<c>agent.schema.json</c>, incorporato dalla specifica), poi i controlli che lo schema non sa esprimere
/// (id e tenant ben formati, durate leggibili). Un manifest che non passa non produce nessun agente.
/// </summary>
public static class AgentManifestParser
{
    private static readonly Lazy<JsonSchema> Schema = new(LoadSchema);

    private static readonly JsonSerializerOptions Options = new() { UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow };

    /// <summary>Legge e valida il manifest.</summary>
    public static ManifestParseResult Parse(string yaml)
    {
        ArgumentNullException.ThrowIfNull(yaml);

        JsonNode? node;
        try
        {
            node = YamlToJson.Parse(yaml);
        }
        catch (FormatException ex)
        {
            return Fail(ex.Message);
        }
        if (node is not JsonObject)
            return Fail("Il manifest deve essere un oggetto YAML.");

        var result = Schema.Value.Evaluate(node, new EvaluationOptions { OutputFormat = OutputFormat.List });
        if (!result.IsValid)
        {
            var errors = result.Details
                .Where(d => d.Errors is { Count: > 0 })
                .SelectMany(d => d.Errors!.Select(e => $"{(string.IsNullOrEmpty(d.InstanceLocation.ToString()) ? "/" : d.InstanceLocation.ToString())}: {e.Value}"))
                .Distinct(StringComparer.Ordinal)
                .ToList();
            return new ManifestParseResult(null, errors.Count > 0 ? errors : ["Il manifest non rispetta lo schema."]);
        }

        AgentManifest? manifest;
        try
        {
            manifest = node.Deserialize<AgentManifest>(Options);
        }
        catch (JsonException ex)
        {
            return Fail("Manifest non leggibile: " + ex.Message);
        }
        if (manifest is null)
            return Fail("Manifest vuoto.");

        var extra = new List<string>();
        if (!Identifiers.IsValidAgentId(manifest.Id)) extra.Add($"/id: id non valido '{manifest.Id}'.");
        if (!Identifiers.IsValidTenantId(manifest.Tenant)) extra.Add($"/tenant: tenant non valido '{manifest.Tenant}'.");
        if (manifest.RiportaA is not null && !Identifiers.IsValidAgentId(manifest.RiportaA)) extra.Add($"/riporta_a: id non valido '{manifest.RiportaA}'.");
        if (AgentManifest.ParseDuration(manifest.Runtime.TimeoutTask) is null) extra.Add("/runtime/timeout_task: durata non valida (attesa come 20m, 2h).");
        if (manifest.Escalation?.Timeout is { } et && AgentManifest.ParseDuration(et) is null) extra.Add("/escalation/timeout: durata non valida.");
        foreach (var lateral in manifest.RelazioniLaterali)
            if (!Identifiers.IsValidAgentId(lateral)) extra.Add($"/relazioni_laterali: id non valido '{lateral}'.");
        foreach (var trigger in manifest.CronTriggers())
        {
            if (!CronSchedule.TryParse(trigger.Expression, out _))
                extra.Add($"/trigger: orario cron non valido '{trigger.Expression}' (servono 5 campi: minuto ora giorno mese giorno-settimana).");
            if (string.IsNullOrWhiteSpace(trigger.Task))
                extra.Add($"/trigger: l'orario '{trigger.Expression}' non dice cosa fare: serve «compito».");
        }

        if (manifest.Runtime.Modo == "resident") extra.Add("/runtime/modo: 'resident' non è disponibile (ADR-003, D-02: niente Channels).");

        return extra.Count > 0 ? new ManifestParseResult(null, extra) : new ManifestParseResult(manifest, []);
    }

    private static ManifestParseResult Fail(string error) => new(null, [error]);

    private static JsonSchema LoadSchema()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("agent.schema.json")
            ?? throw new InvalidOperationException("Schema del manifest non incorporato.");
        using var reader = new StreamReader(stream);
        return JsonSchema.FromText(reader.ReadToEnd());
    }
}
