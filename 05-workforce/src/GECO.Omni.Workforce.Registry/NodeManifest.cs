using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using GECO.Omni.Workforce.Domain;
using Json.Schema;

namespace GECO.Omni.Workforce.Registry;

/// <summary>Il manifest di un nodo (doc 06 §2), nella forma validata da <c>docs/workforce/schemas/node.schema.json</c>.</summary>
public sealed class NodeManifest
{
    /// <summary>Versione dello schema.</summary>
    [JsonPropertyName("apiVersion")] public string ApiVersion { get; init; } = string.Empty;

    /// <summary>Tipo di documento (<c>Node</c>).</summary>
    [JsonPropertyName("kind")] public string Kind { get; init; } = string.Empty;

    /// <summary>Id (<c>node.pc-fisso</c>).</summary>
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    /// <summary><c>server</c>, <c>workstation</c>, <c>laptop</c>.</summary>
    [JsonPropertyName("tipo")] public string Tipo { get; init; } = string.Empty;

    /// <summary><c>windows</c>, <c>linux</c>, <c>macos</c>.</summary>
    [JsonPropertyName("os")] public string Os { get; init; } = string.Empty;

    /// <summary>Vero se il nodo è sempre acceso.</summary>
    [JsonPropertyName("sempre_acceso")] public bool SempreAcceso { get; init; }

    /// <summary>Come svegliarlo, se si può.</summary>
    [JsonPropertyName("wake_on_lan")] public WakeOnLanSpec? WakeOnLan { get; init; }

    /// <summary>Capacità dichiarate (<c>claude-code</c>, <c>chrome:profilo-personale</c>, <c>repo:acme</c>…).</summary>
    [JsonPropertyName("capacita")] public List<string> Capacita { get; init; } = [];

    /// <summary>Limiti di parallelismo.</summary>
    [JsonPropertyName("limiti")] public NodeLimits Limiti { get; init; } = new();

    /// <summary>Finestre di disponibilità e di silenzio.</summary>
    [JsonPropertyName("finestre")] public NodeWindows? Finestre { get; init; }

    /// <summary>Tenant che possono usare il nodo.</summary>
    [JsonPropertyName("tenant_ammessi")] public List<string> TenantAmmessi { get; init; } = [];

    /// <summary><c>attivo</c>, <c>sospeso</c>, <c>dismesso</c>.</summary>
    [JsonPropertyName("stato")] public string Stato { get; init; } = "sospeso";

    /// <summary>Vero se il nodo può ricevere task (stato <c>attivo</c>).</summary>
    public bool IsActive => Stato == "attivo";

    /// <summary>Le fasce di silenzio come intervalli di orario locale.</summary>
    public IReadOnlyList<(TimeSpan Start, TimeSpan End)> QuietHours =>
        (Finestre?.NonDisturbare ?? []).Select(w => (TimeSpan.Parse(w[..5], System.Globalization.CultureInfo.InvariantCulture), TimeSpan.Parse(w[6..], System.Globalization.CultureInfo.InvariantCulture))).ToList();

    /// <summary>Vero se <paramref name="localTime"/> cade in una fascia di silenzio (anche a cavallo della mezzanotte).</summary>
    public bool IsQuiet(TimeSpan localTime) =>
        QuietHours.Any(q => q.Start <= q.End ? localTime >= q.Start && localTime < q.End : localTime >= q.Start || localTime < q.End);
}

/// <summary>Wake-on-LAN di un nodo.</summary>
public sealed class WakeOnLanSpec
{
    /// <summary>Indirizzo MAC (<c>AA:BB:CC:DD:EE:FF</c>).</summary>
    [JsonPropertyName("mac")] public string Mac { get; init; } = string.Empty;

    /// <summary>Il nodo (sempre acceso, sulla stessa LAN) che invia il pacchetto.</summary>
    [JsonPropertyName("via")] public string Via { get; init; } = string.Empty;

    /// <summary>Indirizzo di broadcast della LAN.</summary>
    [JsonPropertyName("broadcast")] public string? Broadcast { get; init; }
}

/// <summary>Limiti di parallelismo di un nodo.</summary>
public sealed class NodeLimits
{
    /// <summary>Sessioni agente in parallelo.</summary>
    [JsonPropertyName("sessioni_parallele")] public int SessioniParallele { get; init; } = 1;

    /// <summary>Sessioni con il browser in parallelo (il lock del browser, ADR-006).</summary>
    [JsonPropertyName("sessioni_browser_parallele")] public int SessioniBrowserParallele { get; init; } = 1;
}

/// <summary>Finestre di un nodo.</summary>
public sealed class NodeWindows
{
    /// <summary>Quando è disponibile (<c>always</c> o fasce).</summary>
    [JsonPropertyName("disponibile")] public string? Disponibile { get; init; }

    /// <summary>Fasce di silenzio (<c>00:00-07:00</c>): niente Wake-on-LAN, salvo urgenze.</summary>
    [JsonPropertyName("non_disturbare")] public List<string> NonDisturbare { get; init; } = [];
}

/// <summary>Esito della lettura di un manifest di nodo.</summary>
/// <param name="Manifest">Il manifest, se valido.</param>
/// <param name="Errors">Gli errori, se non valido.</param>
public sealed record NodeParseResult(NodeManifest? Manifest, IReadOnlyList<string> Errors)
{
    /// <summary>Vero se valido.</summary>
    public bool IsValid => Manifest is not null;
}

/// <summary>Legge un manifest di nodo: stessa disciplina di <see cref="AgentManifestParser"/> (tipi giusti, schema ufficiale incorporato, controlli oltre lo schema).</summary>
public static class NodeManifestParser
{
    private static readonly Lazy<JsonSchema> Schema = new(() =>
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("node.schema.json") ?? throw new InvalidOperationException("Schema del nodo non incorporato.");
        using var reader = new StreamReader(stream);
        return JsonSchema.FromText(reader.ReadToEnd());
    });

    private static readonly JsonSerializerOptions Options = new() { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };

    /// <summary>Legge e valida.</summary>
    public static NodeParseResult Parse(string yaml)
    {
        ArgumentNullException.ThrowIfNull(yaml);
        JsonNode? node;
        try { node = YamlToJson.Parse(yaml); }
        catch (FormatException ex) { return new NodeParseResult(null, [ex.Message]); }
        if (node is not JsonObject)
            return new NodeParseResult(null, ["Il manifest del nodo deve essere un oggetto YAML."]);

        var result = Schema.Value.Evaluate(node, new EvaluationOptions { OutputFormat = OutputFormat.List });
        if (!result.IsValid)
        {
            var errors = result.Details.Where(d => d.Errors is { Count: > 0 })
                .SelectMany(d => d.Errors!.Select(e => $"{(string.IsNullOrEmpty(d.InstanceLocation.ToString()) ? "/" : d.InstanceLocation.ToString())}: {e.Value}")).Distinct(StringComparer.Ordinal).ToList();
            return new NodeParseResult(null, errors.Count > 0 ? errors : ["Il manifest non rispetta lo schema."]);
        }

        NodeManifest? manifest;
        try { manifest = node.Deserialize<NodeManifest>(Options); }
        catch (JsonException ex) { return new NodeParseResult(null, ["Manifest non leggibile: " + ex.Message]); }
        if (manifest is null)
            return new NodeParseResult(null, ["Manifest vuoto."]);

        var extra = new List<string>();
        foreach (var t in manifest.TenantAmmessi.Where(t => !Identifiers.IsValidTenantId(t)))
            extra.Add($"/tenant_ammessi: tenant non valido '{t}'.");
        if (manifest.WakeOnLan is { } w && w.Via == manifest.Id)
            extra.Add("/wake_on_lan/via: un nodo non può svegliare sé stesso.");
        if (manifest.WakeOnLan is { Broadcast: { } b } && !System.Net.IPAddress.TryParse(b, out _))
            extra.Add($"/wake_on_lan/broadcast: indirizzo non valido '{b}'.");
        if (manifest.SempreAcceso && manifest.WakeOnLan is not null)
            extra.Add("/wake_on_lan: un nodo sempre acceso non ha bisogno del Wake-on-LAN.");
        if (manifest.Limiti.SessioniBrowserParallele > manifest.Limiti.SessioniParallele)
            extra.Add("/limiti/sessioni_browser_parallele: non può superare le sessioni parallele.");
        foreach (var q in manifest.Finestre?.NonDisturbare ?? [])
        {
            if (!TimeSpan.TryParse(q[..5], System.Globalization.CultureInfo.InvariantCulture, out var s) || !TimeSpan.TryParse(q[6..], System.Globalization.CultureInfo.InvariantCulture, out var e) || s >= TimeSpan.FromHours(24) || e >= TimeSpan.FromHours(24))
                extra.Add($"/finestre/non_disturbare: fascia non valida '{q}'.");
        }
        return extra.Count > 0 ? new NodeParseResult(null, extra) : new NodeParseResult(manifest, []);
    }
}
