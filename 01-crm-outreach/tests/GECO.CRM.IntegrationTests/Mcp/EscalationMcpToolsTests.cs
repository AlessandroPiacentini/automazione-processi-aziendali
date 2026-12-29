using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace GECO.CRM.IntegrationTests.Mcp;

public class EscalationMcpToolsTests : IAsyncLifetime
{
    private const string TestToken = "test-mcp-token-escalation";

    private CrmMcpWebApplicationFactory _factory = null!;
    private HttpClient _httpClient = null!;
    private McpClient _client = null!;

    public async Task InitializeAsync()
    {
        _factory = new CrmMcpWebApplicationFactory(TestToken);
        _httpClient = _factory.CreateClient();

        var transport = new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Endpoint = new Uri("http://localhost/mcp"),
                AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = $"Bearer {TestToken}" }
            },
            _httpClient,
            loggerFactory: null,
            ownsHttpClient: false);

        _client = await McpClient.CreateAsync(transport);
    }

    public async Task DisposeAsync()
    {
        await _client.DisposeAsync();
        _httpClient.Dispose();
        _factory.Dispose();
    }

    [Fact]
    public async Task CreateEscalation_ThenListEscalations_FindsItOpen()
    {
        var createResult = await _client.CallToolAsync(
            "outreach_create_escalation",
            new Dictionary<string, object?>
            {
                ["type"] = "RispostaAmbigua",
                ["severity"] = "Decisione",
                ["question"] = "La risposta è positiva o solo educata?",
                ["context"] = "Il contatto ha scritto 'interessante, ci risentiamo'.",
                ["recommendedAction"] = "Aspettare una risposta più esplicita, non seguire subito."
            }!);
        Assert.NotEqual(true, createResult.IsError);
        var createdId = GetJson(createResult).GetProperty("id").GetString()!;
        Assert.Equal("Aperta", GetJson(createResult).GetProperty("status").GetString());

        var listResult = await _client.CallToolAsync("outreach_list_escalations", new Dictionary<string, object?>()!);
        Assert.NotEqual(true, listResult.IsError);
        var items = GetJson(listResult).EnumerateArray().ToList();
        Assert.Contains(items, e => e.GetProperty("id").GetString() == createdId);
    }

    [Fact]
    public async Task CreateEscalation_EmptyRecommendedAction_IsError()
    {
        var result = await _client.CallToolAsync(
            "outreach_create_escalation",
            new Dictionary<string, object?>
            {
                ["type"] = "SogliaMetrica",
                ["severity"] = "Urgente",
                ["question"] = "Bounce rate sopra soglia?",
                ["context"] = "18% negli ultimi 50 invii.",
                ["recommendedAction"] = ""
            }!);

        Assert.Equal(true, result.IsError);
    }

    [Fact]
    public async Task ListEscalations_FiltersBySeverity()
    {
        await _client.CallToolAsync(
            "outreach_create_escalation",
            new Dictionary<string, object?>
            {
                ["type"] = "Tracciamento",
                ["severity"] = "Info",
                ["question"] = "Override registrato",
                ["context"] = "Regola morbida ignorata con motivo esplicito.",
                ["recommendedAction"] = "Nessuna azione richiesta, solo per memoria."
            }!);

        var result = await _client.CallToolAsync(
            "outreach_list_escalations", new Dictionary<string, object?> { ["severity"] = "Urgente" }!);

        Assert.NotEqual(true, result.IsError);
        var items = GetJson(result).EnumerateArray().ToList();
        Assert.DoesNotContain(items, e => e.GetProperty("severity").GetString() == "Info");
    }

    // R14: entrambi i tool nuovi invocati con i soli parametri obbligatori (opzionali OMESSI, non null).
    [Fact]
    public async Task NewTools_OmittingOptionalParameters_DoNotFailMarshalling()
    {
        var create = await _client.CallToolAsync(
            "outreach_create_escalation",
            new Dictionary<string, object?>
            {
                ["type"] = "ConflittoContatto",
                ["severity"] = "Decisione",
                ["question"] = "Il dossier dice una cosa, LinkedIn un'altra?",
                ["context"] = "Annuncio aperto per lo stesso ruolo che il dossier dice già coperto.",
                ["recommendedAction"] = "Verificare a mano prima di scrivere."
            }!);
        Assert.NotEqual(true, create.IsError);

        var list = await _client.CallToolAsync("outreach_list_escalations", new Dictionary<string, object?>()!);
        Assert.NotEqual(true, list.IsError);
    }

    private static JsonElement GetJson(CallToolResult result)
    {
        var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        return JsonDocument.Parse(text).RootElement;
    }
}
