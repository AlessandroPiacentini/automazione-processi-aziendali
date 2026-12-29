using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace GECO.CRM.IntegrationTests.Mcp;

public class ForbiddenPhraseMcpToolsTests : IAsyncLifetime
{
    private const string TestToken = "test-mcp-token-forbidden-phrase";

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
    public async Task AddForbiddenPhrase_ThenList_ReturnsIt()
    {
        var addResult = await _client.CallToolAsync(
            "outreach_add_forbidden_phrase",
            new Dictionary<string, object?> { ["phrase"] = "frase globale di prova", ["reason"] = "motivo di prova" }!);
        Assert.NotEqual(true, addResult.IsError);
        var added = GetJson(addResult);
        Assert.Equal("frase globale di prova", added.GetProperty("phrase").GetString());
        Assert.True(added.GetProperty("isActive").GetBoolean());
        Assert.False(added.TryGetProperty("verticalId", out var verticalIdProp) && verticalIdProp.ValueKind != JsonValueKind.Null);

        var listResult = await _client.CallToolAsync("outreach_list_forbidden_phrases", new Dictionary<string, object?>()!);
        Assert.NotEqual(true, listResult.IsError);
        var phrases = GetJson(listResult).EnumerateArray().ToList();
        Assert.Contains(phrases, p => p.GetProperty("phrase").GetString() == "frase globale di prova");
    }

    [Fact]
    public async Task AddForbiddenPhrase_ScopedToVertical_NotReturnedInGlobalList_ButReturnedWhenFilteredByVertical()
    {
        var upsertVertical = await _client.CallToolAsync(
            "outreach_upsert_vertical", new Dictionary<string, object?> { ["key"] = "dogane", ["name"] = "Dogane" }!);
        Assert.NotEqual(true, upsertVertical.IsError);

        var addResult = await _client.CallToolAsync(
            "outreach_add_forbidden_phrase",
            new Dictionary<string, object?>
            {
                ["phrase"] = "frase specifica del verticale dogane",
                ["reason"] = "motivo",
                ["verticalKey"] = "dogane"
            }!);
        Assert.NotEqual(true, addResult.IsError);

        var globalList = GetJson(await _client.CallToolAsync("outreach_list_forbidden_phrases", new Dictionary<string, object?>()!))
            .EnumerateArray().ToList();
        Assert.DoesNotContain(globalList, p => p.GetProperty("phrase").GetString() == "frase specifica del verticale dogane");

        var verticalList = GetJson(await _client.CallToolAsync(
                "outreach_list_forbidden_phrases", new Dictionary<string, object?> { ["verticalKey"] = "dogane" }!))
            .EnumerateArray().ToList();
        Assert.Contains(verticalList, p => p.GetProperty("phrase").GetString() == "frase specifica del verticale dogane");
    }

    [Fact]
    public async Task AddForbiddenPhrase_EmptyPhrase_IsError()
    {
        var result = await _client.CallToolAsync(
            "outreach_add_forbidden_phrase", new Dictionary<string, object?> { ["phrase"] = "", ["reason"] = "motivo" }!);

        Assert.Equal(true, result.IsError);
    }

    [Fact]
    public async Task AddForbiddenPhrase_UnknownVerticalKey_IsError()
    {
        var result = await _client.CallToolAsync(
            "outreach_add_forbidden_phrase",
            new Dictionary<string, object?> { ["phrase"] = "frase", ["reason"] = "motivo", ["verticalKey"] = "non-esiste" }!);

        Assert.Equal(true, result.IsError);
    }

    // R14: entrambi i tool nuovi invocati con i soli parametri obbligatori (opzionali OMESSI, non null).
    [Fact]
    public async Task NewTools_OmittingOptionalParameters_DoNotFailMarshalling()
    {
        var add = await _client.CallToolAsync(
            "outreach_add_forbidden_phrase",
            new Dictionary<string, object?> { ["phrase"] = "frase minima", ["reason"] = "motivo minimo" }!);
        Assert.NotEqual(true, add.IsError);

        var list = await _client.CallToolAsync("outreach_list_forbidden_phrases", new Dictionary<string, object?>()!);
        Assert.NotEqual(true, list.IsError);
    }

    // Criterio di accettazione letterale T12.5: nessun tool MCP consente di disattivare una voce.
    [Fact]
    public async Task NoMcpToolCanDeactivateAForbiddenPhrase()
    {
        var tools = await _client.ListToolsAsync();
        Assert.DoesNotContain(tools, t => t.Name.Contains("deactivate", StringComparison.OrdinalIgnoreCase)
            && t.Name.Contains("phrase", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(tools, t => t.Name == "outreach_deactivate_forbidden_phrase");
    }

    private static JsonElement GetJson(CallToolResult result)
    {
        var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        return JsonDocument.Parse(text).RootElement;
    }
}
