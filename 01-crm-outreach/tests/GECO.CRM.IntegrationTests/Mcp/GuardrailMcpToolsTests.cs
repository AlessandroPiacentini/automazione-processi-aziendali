using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace GECO.CRM.IntegrationTests.Mcp;

public class GuardrailMcpToolsTests : IAsyncLifetime
{
    private const string TestToken = "test-mcp-token-guardrail";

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
    public async Task DisableSending_ThenGetGuardrailState_ShowsDisabledGlobalScope()
    {
        var disableResult = await _client.CallToolAsync(
            "outreach_disable_sending", new Dictionary<string, object?> { ["reason"] = "anomalia rilevata dall'agente" }!);
        Assert.NotEqual(true, disableResult.IsError);
        var disabled = GetJson(disableResult);
        Assert.Equal("global", disabled.GetProperty("scope").GetString());
        Assert.False(disabled.GetProperty("sendingEnabled").GetBoolean());

        var stateResult = await _client.CallToolAsync("outreach_get_guardrail_state", new Dictionary<string, object?>()!);
        Assert.NotEqual(true, stateResult.IsError);
        var states = GetJson(stateResult).EnumerateArray().ToList();
        Assert.Contains(states, s => s.GetProperty("scope").GetString() == "global" && !s.GetProperty("sendingEnabled").GetBoolean());
    }

    [Fact]
    public async Task DisableSending_UnknownVerticalKey_IsError()
    {
        var result = await _client.CallToolAsync(
            "outreach_disable_sending",
            new Dictionary<string, object?> { ["reason"] = "motivo", ["verticalKey"] = "non-esiste-davvero" }!);

        Assert.Equal(true, result.IsError);
    }

    [Fact]
    public async Task DisableSending_EmptyReason_IsError()
    {
        var result = await _client.CallToolAsync(
            "outreach_disable_sending", new Dictionary<string, object?> { ["reason"] = "" }!);

        Assert.Equal(true, result.IsError);
    }

    // R14: entrambi i tool nuovi invocati con i soli parametri obbligatori (opzionali OMESSI, non null).
    [Fact]
    public async Task NewTools_OmittingOptionalParameters_DoNotFailMarshalling()
    {
        var disable = await _client.CallToolAsync(
            "outreach_disable_sending", new Dictionary<string, object?> { ["reason"] = "motivo minimo" }!);
        Assert.NotEqual(true, disable.IsError);

        var state = await _client.CallToolAsync("outreach_get_guardrail_state", new Dictionary<string, object?>()!);
        Assert.NotEqual(true, state.IsError);
    }

    private static JsonElement GetJson(CallToolResult result)
    {
        var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        return JsonDocument.Parse(text).RootElement;
    }
}
