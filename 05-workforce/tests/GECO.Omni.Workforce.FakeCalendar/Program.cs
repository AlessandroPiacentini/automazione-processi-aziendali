using System.Text.Json;
using System.Text.Json.Nodes;
using GECO.Omni.Mcp.Abstractions;
using GECO.Omni.Mcp.Server.Extensions;
using GECO.Omni.Mcp.Transport.Stdio;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

Console.InputEncoding = new System.Text.UTF8Encoding(false); // il trasporto stdio di Omni usa il code page del sistema
Console.OutputEncoding = new System.Text.UTF8Encoding(false);

var log = Environment.GetEnvironmentVariable("FAKE_CALENDAR_LOG");
var events = new List<JsonObject>
{
    new() { ["calendar_id"] = "c1", ["uid"] = "e1", ["title"] = "Call con Rossi", ["start"] = "2026-11-18T14:00:00", ["end"] = "2026-11-18T15:00:00" },
    new() { ["calendar_id"] = "c1", ["uid"] = "e2", ["title"] = "Pranzo", ["start"] = "2026-11-18T12:30:00", ["end"] = "2026-11-18T13:30:00" },
};
var gate = new object();

void Record(string tool, JsonElement args)
{
    if (log is null) return;
    lock (gate) File.AppendAllText(log, tool + " " + args.GetRawText() + Environment.NewLine);
}

string Respond(string tool, JsonElement args)
{
    lock (gate)
    {
        switch (tool)
        {
            case "calendar_list_events":
            case "calendar_search_events":
                return new JsonArray(events.Select(e => (JsonNode?)e.DeepClone()).ToArray()).ToJsonString();
            case "calendar_list_calendars":
                return """[{"id":"c1","name":"Personale","readOnly":false}]""";
            case "calendar_find_free_slots":
                return """[{"start":"2026-11-18T09:00:00","end":"2026-11-18T12:00:00"},{"start":"2026-11-18T15:00:00","end":"2026-11-18T19:00:00"}]""";
            case "calendar_get_event":
                return (events.FirstOrDefault(e => e["uid"]!.GetValue<string>() == Str(args, "uid")) ?? new JsonObject { ["errore"] = "evento non trovato" }).ToJsonString();
            case "calendar_update_event":
                var ev = events.FirstOrDefault(e => e["uid"]!.GetValue<string>() == Str(args, "uid"));
                if (ev is null) return """{"errore":"evento non trovato"}""";
                foreach (var key in new[] { "title", "start", "end" })
                    if (Str(args, key) is { } v) ev[key] = v;
                return ev.ToJsonString();
            case "calendar_create_event":
                var created = new JsonObject { ["calendar_id"] = "c1", ["uid"] = "e" + (events.Count + 1), ["title"] = Str(args, "title"), ["start"] = Str(args, "start"), ["end"] = Str(args, "end") };
                events.Add(created);
                return created.ToJsonString();
            case "calendar_delete_event":
                events.RemoveAll(e => e["uid"]!.GetValue<string>() == Str(args, "uid"));
                return """{"cancellato":true}""";
            default:
                return """{"errore":"tool sconosciuto"}""";
        }
    }
}

static string? Str(JsonElement a, string name) => a.ValueKind == JsonValueKind.Object && a.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

var builder = Host.CreateApplicationBuilder();
builder.Logging.ClearProviders();
builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);
builder.Services.AddSingleton<IMcpTransport>(sp => new StdioServerTransport(sp.GetRequiredService<ILogger<StdioServerTransport>>()));
builder.Services.AddMcpServer(o => { o.Name = "geco-calendar"; o.Version = "0.0.1-fake"; });

void Add(string name, string description, string schema) =>
    builder.Services.AddSingleton<IMcpServerTool>(new FakeTool(name, description, schema, (t, a) => { Record(t, a); return Respond(t, a); }));

const string Empty = """{ "type": "object", "properties": {} }""";
Add("calendar_list_calendars", "Elenca i calendari.", Empty);
Add("calendar_list_events", "Elenca gli eventi in un intervallo.", """{ "type": "object", "properties": { "from": { "type": "string" }, "to": { "type": "string" } } }""");
Add("calendar_search_events", "Cerca eventi per testo.", """{ "type": "object", "properties": { "query": { "type": "string" } } }""");
Add("calendar_get_event", "Legge un evento.", """{ "type": "object", "properties": { "calendar_id": { "type": "string" }, "uid": { "type": "string" } }, "required": ["uid"] }""");
Add("calendar_find_free_slots", "Trova slot liberi.", """{ "type": "object", "properties": { "from": { "type": "string" }, "to": { "type": "string" }, "duration_minutes": { "type": "integer" } } }""");
Add("calendar_create_event", "Crea un evento.", """{ "type": "object", "properties": { "calendar_id": { "type": "string" }, "title": { "type": "string" }, "start": { "type": "string" }, "end": { "type": "string" }, "attendees": { "type": "array", "items": { "type": "string" } } }, "required": ["title", "start"] }""");
Add("calendar_update_event", "Aggiorna un evento (titolo, inizio, fine).", """{ "type": "object", "properties": { "calendar_id": { "type": "string" }, "uid": { "type": "string" }, "title": { "type": "string" }, "start": { "type": "string" }, "end": { "type": "string" } }, "required": ["calendar_id", "uid"] }""");
Add("calendar_delete_event", "Cancella un evento.", """{ "type": "object", "properties": { "calendar_id": { "type": "string" }, "uid": { "type": "string" } }, "required": ["uid"] }""");

await builder.Build().RunAsync();

internal sealed class FakeTool(string name, string description, string schema, Func<string, JsonElement, string> run) : IMcpServerTool
{
    private readonly JsonElement _schema = JsonDocument.Parse(schema).RootElement.Clone();
    public string Name => name;
    public string? Title => name;
    public string Description => description;
    public JsonElement InputSchema => _schema;
    public JsonElement? OutputSchema => null;
    public IReadOnlyDictionary<string, object?> Annotations { get; } = new Dictionary<string, object?>();
    public ValueTask<McpToolCallResult> InvokeAsync(McpToolCallRequest request, CancellationToken ct) => ValueTask.FromResult(McpToolCallResult.Text(run(name, request.Arguments)));
}
