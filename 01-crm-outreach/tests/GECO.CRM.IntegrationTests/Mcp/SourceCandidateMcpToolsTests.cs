using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace GECO.CRM.IntegrationTests.Mcp;

public class SourceCandidateMcpToolsTests : IAsyncLifetime
{
    private const string TestToken = "test-mcp-token-source-candidate";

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

    private async Task SeedVerticalAsync(string key = "dogane") =>
        Assert.NotEqual(true, (await _client.CallToolAsync(
            "outreach_upsert_vertical", new Dictionary<string, object?> { ["key"] = key, ["name"] = "Dogane" }!)).IsError);

    private static string BuildBatchWith50CandidatesAnd10Duplicates()
    {
        var items = new List<object>();
        for (var i = 0; i < 40; i++)
        {
            items.Add(new { rawName = $"Azienda Test {i} Srl", sourceName = "LinkedIn" });
        }
        for (var i = 0; i < 10; i++) // duplicano i primi 10 (stesso rawName → stesso DedupKey normalizzato)
        {
            items.Add(new { rawName = $"Azienda Test {i} Srl", sourceName = "SitoWeb" });
        }
        return JsonSerializer.Serialize(items);
    }

    [Fact]
    public async Task AddCandidates_50With10Duplicates_Creates40_FlagsAsDuplicate10_NoException()
    {
        await SeedVerticalAsync();
        var payload = BuildBatchWith50CandidatesAnd10Duplicates();

        var result = await _client.CallToolAsync(
            "outreach_add_candidates", new Dictionary<string, object?> { ["verticalKey"] = "dogane", ["candidatesJson"] = payload }!);

        Assert.NotEqual(true, result.IsError);
        var json = GetJson(result);
        Assert.Equal(40, json.GetProperty("created").GetInt32());
        Assert.Equal(10, json.GetProperty("duplicates").GetInt32());
    }

    [Fact]
    public async Task AddCandidates_SamePayloadTwice_SecondRunCreatesZero()
    {
        await SeedVerticalAsync();
        var payload = BuildBatchWith50CandidatesAnd10Duplicates();

        await _client.CallToolAsync(
            "outreach_add_candidates", new Dictionary<string, object?> { ["verticalKey"] = "dogane", ["candidatesJson"] = payload }!);

        var second = await _client.CallToolAsync(
            "outreach_add_candidates", new Dictionary<string, object?> { ["verticalKey"] = "dogane", ["candidatesJson"] = payload }!);

        Assert.NotEqual(true, second.IsError);
        var json = GetJson(second);
        Assert.Equal(0, json.GetProperty("created").GetInt32());
        Assert.Equal(50, json.GetProperty("duplicates").GetInt32());
    }

    [Fact]
    public async Task PromoteCandidate_AziendaAlreadyExists_NoNewAzienda_MarksDuplicate()
    {
        await SeedVerticalAsync();

        var upsertAzienda = await _client.CallToolAsync(
            "outreach_upsert_azienda",
            new Dictionary<string, object?> { ["verticalKey"] = "dogane", ["name"] = "Spedizioni Adriatiche Srl", ["sourceName"] = "LinkedIn" }!);
        var existingAziendaId = GetJson(upsertAzienda).GetProperty("azienda").GetProperty("id").GetString()!;

        var beforeCount = GetJson(await _client.CallToolAsync(
            "outreach_search_aziende", new Dictionary<string, object?> { ["verticalKey"] = "dogane" }!)).GetProperty("totalCount").GetInt32();

        var addResult = await _client.CallToolAsync(
            "outreach_add_candidates",
            new Dictionary<string, object?>
            {
                ["verticalKey"] = "dogane",
                ["candidatesJson"] = JsonSerializer.Serialize(new[] { new { rawName = "Spedizioni Adriatiche S.r.l.", sourceName = "SitoWeb" } })
            }!);
        Assert.Equal(1, GetJson(addResult).GetProperty("created").GetInt32());

        var list = GetJson(await _client.CallToolAsync(
            "outreach_list_candidates", new Dictionary<string, object?> { ["verticalKey"] = "dogane" }!));
        var candidateId = list.GetProperty("items").EnumerateArray().Single().GetProperty("id").GetString()!;

        var promoteResult = await _client.CallToolAsync(
            "outreach_promote_candidate", new Dictionary<string, object?> { ["candidateId"] = candidateId }!);
        Assert.NotEqual(true, promoteResult.IsError);
        var promoted = GetJson(promoteResult);
        Assert.Equal("Duplicato", promoted.GetProperty("status").GetString());
        Assert.Equal(existingAziendaId, promoted.GetProperty("promotedToAziendaId").GetString());

        var afterCount = GetJson(await _client.CallToolAsync(
            "outreach_search_aziende", new Dictionary<string, object?> { ["verticalKey"] = "dogane" }!)).GetProperty("totalCount").GetInt32();
        Assert.Equal(beforeCount, afterCount); // nessuna azienda duplicata creata
    }

    [Fact]
    public async Task PromoteCandidate_NoExistingAzienda_CreatesNewOne()
    {
        await SeedVerticalAsync();
        await _client.CallToolAsync(
            "outreach_add_candidates",
            new Dictionary<string, object?>
            {
                ["verticalKey"] = "dogane",
                ["candidatesJson"] = JsonSerializer.Serialize(new[] { new { rawName = "Nuova Azienda Mai Vista Srl", sourceName = "LinkedIn" } })
            }!);
        var list = GetJson(await _client.CallToolAsync(
            "outreach_list_candidates", new Dictionary<string, object?> { ["verticalKey"] = "dogane" }!));
        var candidateId = list.GetProperty("items").EnumerateArray().Single().GetProperty("id").GetString()!;

        var promoteResult = await _client.CallToolAsync(
            "outreach_promote_candidate", new Dictionary<string, object?> { ["candidateId"] = candidateId }!);

        Assert.NotEqual(true, promoteResult.IsError);
        var promoted = GetJson(promoteResult);
        Assert.Equal("Promosso", promoted.GetProperty("status").GetString());
        Assert.False(string.IsNullOrWhiteSpace(promoted.GetProperty("promotedToAziendaId").GetString()));
    }

    [Fact]
    public async Task DiscardCandidate_SetsScartatoWithReason()
    {
        await SeedVerticalAsync();
        await _client.CallToolAsync(
            "outreach_add_candidates",
            new Dictionary<string, object?>
            {
                ["verticalKey"] = "dogane",
                ["candidatesJson"] = JsonSerializer.Serialize(new[] { new { rawName = "Da Scartare Srl", sourceName = "LinkedIn" } })
            }!);
        var list = GetJson(await _client.CallToolAsync(
            "outreach_list_candidates", new Dictionary<string, object?> { ["verticalKey"] = "dogane" }!));
        var candidateId = list.GetProperty("items").EnumerateArray().Single().GetProperty("id").GetString()!;

        var result = await _client.CallToolAsync(
            "outreach_discard_candidate", new Dictionary<string, object?> { ["candidateId"] = candidateId, ["reason"] = "fuori target" }!);

        Assert.NotEqual(true, result.IsError);
        var json = GetJson(result);
        Assert.Equal("Scartato", json.GetProperty("status").GetString());
        Assert.Equal("fuori target", json.GetProperty("discardReason").GetString());
    }

    // R14: tutti i tool nuovi invocati con i soli parametri obbligatori (opzionali OMESSI, non null).
    [Fact]
    public async Task NewTools_OmittingOptionalParameters_DoNotFailMarshalling()
    {
        await SeedVerticalAsync();

        var add = await _client.CallToolAsync(
            "outreach_add_candidates",
            new Dictionary<string, object?>
            {
                ["verticalKey"] = "dogane",
                ["candidatesJson"] = JsonSerializer.Serialize(new[] { new { rawName = "R14 Srl", sourceName = "LinkedIn" } })
            }!);
        Assert.NotEqual(true, add.IsError);

        var list = await _client.CallToolAsync(
            "outreach_list_candidates", new Dictionary<string, object?> { ["verticalKey"] = "dogane" }!);
        Assert.NotEqual(true, list.IsError);
    }

    private static JsonElement GetJson(CallToolResult result)
    {
        var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        return JsonDocument.Parse(text).RootElement;
    }
}
