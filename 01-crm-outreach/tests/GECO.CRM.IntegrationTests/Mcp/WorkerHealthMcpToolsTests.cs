using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace GECO.CRM.IntegrationTests.Mcp;

public class WorkerHealthMcpToolsTests : IAsyncLifetime
{
    private const string TestToken = "test-mcp-token-worker-health";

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
    public async Task GetWorkerHealth_NoHeartbeatsEver_ReturnsEmptyArray_NotError()
    {
        var result = await _client.CallToolAsync("outreach_worker_health", new Dictionary<string, object?>()!);

        Assert.NotEqual(true, result.IsError);
        var health = GetJson(result);
        Assert.Equal(JsonValueKind.Array, health.ValueKind);
        Assert.Empty(health.EnumerateArray());
    }

    private static JsonElement GetJson(CallToolResult result)
    {
        var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        return JsonDocument.Parse(text).RootElement;
    }
}
