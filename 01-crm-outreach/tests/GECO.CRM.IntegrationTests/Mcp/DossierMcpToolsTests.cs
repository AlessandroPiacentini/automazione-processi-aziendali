using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace GECO.CRM.IntegrationTests.Mcp;

public class DossierMcpToolsTests : IAsyncLifetime
{
    private const string TestToken = "test-mcp-token-dossier";
    private const string ValidSourcesJson = """[{"url":"https://example.com","titolo":"Sito"}]""";
    private const string ValidContentJson = """{"controprove":[]}""";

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

    private async Task<string> SeedAziendaAsync(string name = "Spedizioni Adriatiche Srl")
    {
        Assert.NotEqual(true, (await _client.CallToolAsync(
            "outreach_upsert_vertical", new Dictionary<string, object?> { ["key"] = "dogane", ["name"] = "Dogane" }!)).IsError);

        var result = await _client.CallToolAsync(
            "outreach_upsert_azienda", new Dictionary<string, object?> { ["verticalKey"] = "dogane", ["name"] = name, ["sourceName"] = "LinkedIn" }!);
        return GetJson(result).GetProperty("azienda").GetProperty("id").GetString()!;
    }

    private async Task<(string AziendaId, string ContactId)> SeedAziendaWithContactAsync(string stage = "Nuovo")
    {
        var aziendaId = await SeedAziendaAsync();
        var contactResult = await _client.CallToolAsync(
            "outreach_upsert_contact",
            new Dictionary<string, object?> { ["fullName"] = "Mario Rossi", ["source"] = "RicercaMail", ["aziendaId"] = aziendaId }!);
        var contactId = GetJson(contactResult).GetProperty("id").GetString()!;

        if (stage != "Nuovo")
        {
            Assert.NotEqual(true, (await _client.CallToolAsync(
                "outreach_set_stage", new Dictionary<string, object?> { ["contactId"] = contactId, ["stage"] = stage }!)).IsError);
        }

        return (aziendaId, contactId);
    }

    [Fact]
    public async Task SaveDossier_CompletoOnContactNotYetRisposto_IsRejected_WithExplanatoryMessage()
    {
        var (aziendaId, contactId) = await SeedAziendaWithContactAsync("Nuovo");

        var result = await _client.CallToolAsync(
            "outreach_save_dossier",
            new Dictionary<string, object?>
            {
                ["aziendaId"] = aziendaId, ["contactId"] = contactId, ["depth"] = "Completo",
                ["contentJson"] = ValidContentJson, ["sourcesJson"] = ValidSourcesJson
            }!);

        Assert.Equal(true, result.IsError);
        var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        Assert.Contains("Nuovo", text);
    }

    [Fact]
    public async Task SaveDossier_CompletoOnContactAlreadyRisposto_IsAccepted()
    {
        var (aziendaId, contactId) = await SeedAziendaWithContactAsync("Risposto");

        var result = await _client.CallToolAsync(
            "outreach_save_dossier",
            new Dictionary<string, object?>
            {
                ["aziendaId"] = aziendaId, ["contactId"] = contactId, ["depth"] = "Completo",
                ["contentJson"] = ValidContentJson, ["sourcesJson"] = ValidSourcesJson
            }!);

        Assert.NotEqual(true, result.IsError);
        Assert.Equal("Completo", GetJson(result).GetProperty("depth").GetString());
    }

    [Fact]
    public async Task SaveDossier_MedioOnContactNotYetRisposto_IsNeverRejected()
    {
        var (aziendaId, contactId) = await SeedAziendaWithContactAsync("Nuovo");

        var result = await _client.CallToolAsync(
            "outreach_save_dossier",
            new Dictionary<string, object?>
            {
                ["aziendaId"] = aziendaId, ["contactId"] = contactId, ["depth"] = "Medio",
                ["contentJson"] = ValidContentJson, ["sourcesJson"] = ValidSourcesJson
            }!);

        Assert.NotEqual(true, result.IsError); // solo Completo è vincolato dalla soglia (T15.3 punto 2)
    }

    [Fact]
    public async Task SaveDossier_InvalidatesThesisTrue_OpensEscalation_DiscardsAzienda()
    {
        var aziendaId = await SeedAziendaAsync();

        var result = await _client.CallToolAsync(
            "outreach_save_dossier",
            new Dictionary<string, object?>
            {
                ["aziendaId"] = aziendaId, ["depth"] = "Medio", ["contentJson"] = ValidContentJson,
                ["sourcesJson"] = ValidSourcesJson, ["confidence"] = 0.9, ["invalidatesThesis"] = true
            }!);

        Assert.NotEqual(true, result.IsError);
        var json = GetJson(result);
        Assert.True(json.GetProperty("invalidatesThesis").GetBoolean());

        var escalations = GetJson(await _client.CallToolAsync(
            "outreach_list_escalations", new Dictionary<string, object?>()!)).EnumerateArray().ToList();
        Assert.Contains(escalations, e => e.GetProperty("type").GetString() == "TesiInvalidata");

        var azienda = GetJson(await _client.CallToolAsync(
            "outreach_get_azienda", new Dictionary<string, object?> { ["aziendaId"] = aziendaId }!));
        Assert.Equal("Scartata", azienda.GetProperty("azienda").GetProperty("status").GetString());
    }

    [Fact]
    public async Task SaveDossier_InvalidatesThesisFalse_NoEscalation_AziendaUnchanged()
    {
        var aziendaId = await SeedAziendaAsync();

        await _client.CallToolAsync(
            "outreach_save_dossier",
            new Dictionary<string, object?>
            {
                ["aziendaId"] = aziendaId, ["contentJson"] = ValidContentJson, ["sourcesJson"] = ValidSourcesJson
            }!);

        var azienda = GetJson(await _client.CallToolAsync(
            "outreach_get_azienda", new Dictionary<string, object?> { ["aziendaId"] = aziendaId }!));
        Assert.Equal("Candidata", azienda.GetProperty("azienda").GetProperty("status").GetString());
    }

    [Fact]
    public async Task SaveDossier_Twice_CreatesV1ThenV2_GetDossierReturnsV2()
    {
        var aziendaId = await SeedAziendaAsync();

        var first = await _client.CallToolAsync(
            "outreach_save_dossier",
            new Dictionary<string, object?> { ["aziendaId"] = aziendaId, ["contentJson"] = ValidContentJson, ["sourcesJson"] = ValidSourcesJson }!);
        Assert.Equal(1, GetJson(first).GetProperty("version").GetInt32());

        var second = await _client.CallToolAsync(
            "outreach_save_dossier",
            new Dictionary<string, object?> { ["aziendaId"] = aziendaId, ["contentJson"] = ValidContentJson, ["sourcesJson"] = ValidSourcesJson, ["confidence"] = 0.9 }!);
        Assert.Equal(2, GetJson(second).GetProperty("version").GetInt32());

        var active = GetJson(await _client.CallToolAsync(
            "outreach_get_dossier", new Dictionary<string, object?> { ["aziendaId"] = aziendaId }!));
        Assert.Equal(2, active.GetProperty("version").GetInt32());
        Assert.Equal(0.9, active.GetProperty("confidence").GetDouble());
    }

    [Fact]
    public async Task SaveDossier_EmptySources_IsError()
    {
        var aziendaId = await SeedAziendaAsync();

        var result = await _client.CallToolAsync(
            "outreach_save_dossier",
            new Dictionary<string, object?> { ["aziendaId"] = aziendaId, ["contentJson"] = ValidContentJson, ["sourcesJson"] = "[]" }!);

        Assert.Equal(true, result.IsError);
    }

    [Fact]
    public async Task GetDossier_NeverSaved_ReturnsNull()
    {
        var aziendaId = await SeedAziendaAsync();

        var result = await _client.CallToolAsync(
            "outreach_get_dossier", new Dictionary<string, object?> { ["aziendaId"] = aziendaId }!);

        Assert.NotEqual(true, result.IsError);
        Assert.Empty(result.Content);
    }

    // R14: parametri opzionali omessi.
    [Fact]
    public async Task NewTools_OmittingOptionalParameters_DoNotFailMarshalling()
    {
        var aziendaId = await SeedAziendaAsync();

        var save = await _client.CallToolAsync(
            "outreach_save_dossier", new Dictionary<string, object?> { ["aziendaId"] = aziendaId }!);
        // Senza contentJson/sourcesJson (default "") -> errore applicativo atteso (fonti vuote), non un errore di marshalling.
        Assert.Equal(true, save.IsError);

        var get = await _client.CallToolAsync(
            "outreach_get_dossier", new Dictionary<string, object?> { ["aziendaId"] = aziendaId }!);
        Assert.NotEqual(true, get.IsError);

        var expiring = await _client.CallToolAsync("outreach_list_expiring_dossiers", new Dictionary<string, object?>()!);
        Assert.NotEqual(true, expiring.IsError);
    }

    private static JsonElement GetJson(CallToolResult result)
    {
        var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        return JsonDocument.Parse(text).RootElement;
    }
}
