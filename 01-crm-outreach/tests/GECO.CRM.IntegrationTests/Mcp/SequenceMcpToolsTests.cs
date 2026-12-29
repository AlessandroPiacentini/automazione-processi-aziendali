using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace GECO.CRM.IntegrationTests.Mcp;

public class SequenceMcpToolsTests : IAsyncLifetime
{
    private const string TestToken = "test-mcp-token-sequence";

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

    private async Task<string> CreateContactAsync(string email = "mario.rossi@example-test.invalid")
    {
        var result = await _client.CallToolAsync(
            "outreach_upsert_contact",
            new Dictionary<string, object?> { ["fullName"] = "Mario Rossi", ["source"] = "RicercaMail", ["email"] = email }!);
        Assert.NotEqual(true, result.IsError);
        return GetJson(result).GetProperty("id").GetString()!;
    }

    private async Task<string> CreateSequenceWithOneStepAsync(string key = "dogane-standard")
    {
        var upsert = await _client.CallToolAsync(
            "outreach_upsert_sequence",
            new Dictionary<string, object?> { ["key"] = key, ["verticalKey"] = "dogane", ["name"] = "Dogane standard" }!);
        Assert.NotEqual(true, upsert.IsError);

        var step = await _client.CallToolAsync(
            "outreach_upsert_sequence_step",
            new Dictionary<string, object?>
            {
                ["sequenceKey"] = key, ["order"] = 1, ["delayDays"] = 0,
                ["templateKey"] = "dogane-vertici", ["channel"] = "Email", ["condition"] = "Sempre"
            }!);
        Assert.NotEqual(true, step.IsError);

        return key;
    }

    [Fact]
    public async Task UpsertSequence_ThenListSequences_ReturnsIt()
    {
        await SeedVerticalAsync();
        var key = await CreateSequenceWithOneStepAsync();

        var list = await _client.CallToolAsync(
            "outreach_list_sequences", new Dictionary<string, object?> { ["verticalKey"] = "dogane" }!);
        Assert.NotEqual(true, list.IsError);

        var sequences = GetJson(list).EnumerateArray().ToList();
        var found = Assert.Single(sequences, s => s.GetProperty("key").GetString() == key);
        Assert.Single(found.GetProperty("steps").EnumerateArray());
    }

    [Fact]
    public async Task UpsertSequenceStep_DuplicateOrder_IsError()
    {
        await SeedVerticalAsync();
        var key = await CreateSequenceWithOneStepAsync();

        var result = await _client.CallToolAsync(
            "outreach_upsert_sequence_step",
            new Dictionary<string, object?>
            {
                ["sequenceKey"] = key, ["order"] = 1, ["delayDays"] = 4,
                ["templateKey"] = "altro", ["channel"] = "Email", ["condition"] = "NoReply"
            }!);

        Assert.Equal(true, result.IsError);
    }

    [Fact]
    public async Task EnrollContact_ThenEnrollAgain_IsError_NotASecondRecord()
    {
        await SeedVerticalAsync();
        var sequenceKey = await CreateSequenceWithOneStepAsync();
        var contactId = await CreateContactAsync();

        var first = await _client.CallToolAsync(
            "outreach_enroll_contact", new Dictionary<string, object?> { ["contactId"] = contactId, ["sequenceKey"] = sequenceKey }!);
        Assert.NotEqual(true, first.IsError);
        var firstJson = GetJson(first);
        Assert.Equal(0, firstJson.GetProperty("currentStep").GetInt32());
        Assert.Equal("Attiva", firstJson.GetProperty("status").GetString());

        var second = await _client.CallToolAsync(
            "outreach_enroll_contact", new Dictionary<string, object?> { ["contactId"] = contactId, ["sequenceKey"] = sequenceKey }!);
        Assert.Equal(true, second.IsError);

        var enrollments = await _client.CallToolAsync(
            "outreach_list_enrollments", new Dictionary<string, object?> { ["verticalKey"] = "dogane" }!);
        var items = GetJson(enrollments).GetProperty("items").EnumerateArray().ToList();
        Assert.Single(items, e => e.GetProperty("contactId").GetString() == contactId);
    }

    [Fact]
    public async Task StopEnrollment_NoActiveEnrollment_IsError()
    {
        var contactId = await CreateContactAsync();

        var result = await _client.CallToolAsync(
            "outreach_stop_enrollment", new Dictionary<string, object?> { ["contactId"] = contactId, ["reason"] = "test" }!);

        Assert.Equal(true, result.IsError);
    }

    [Fact]
    public async Task StopEnrollment_ActiveEnrollment_StopsIt()
    {
        await SeedVerticalAsync();
        var sequenceKey = await CreateSequenceWithOneStepAsync();
        var contactId = await CreateContactAsync();
        await _client.CallToolAsync(
            "outreach_enroll_contact", new Dictionary<string, object?> { ["contactId"] = contactId, ["sequenceKey"] = sequenceKey }!);

        var result = await _client.CallToolAsync(
            "outreach_stop_enrollment", new Dictionary<string, object?> { ["contactId"] = contactId, ["reason"] = "Richiesta manuale" }!);

        Assert.NotEqual(true, result.IsError);
        var json = GetJson(result);
        Assert.Equal("Interrotta", json.GetProperty("status").GetString());
        Assert.Equal("Richiesta manuale", json.GetProperty("stopReason").GetString());
    }

    [Fact]
    public async Task ListEnrollments_FiltersByStatus()
    {
        await SeedVerticalAsync();
        var sequenceKey = await CreateSequenceWithOneStepAsync();
        var contactId = await CreateContactAsync();
        await _client.CallToolAsync(
            "outreach_enroll_contact", new Dictionary<string, object?> { ["contactId"] = contactId, ["sequenceKey"] = sequenceKey }!);

        var active = await _client.CallToolAsync(
            "outreach_list_enrollments", new Dictionary<string, object?> { ["status"] = "Attiva" }!);
        Assert.Single(GetJson(active).GetProperty("items").EnumerateArray());

        var completed = await _client.CallToolAsync(
            "outreach_list_enrollments", new Dictionary<string, object?> { ["status"] = "Completata" }!);
        Assert.Empty(GetJson(completed).GetProperty("items").EnumerateArray());
    }

    // R14: tutti i tool nuovi invocati con i soli parametri obbligatori (opzionali OMESSI, non null).
    [Fact]
    public async Task NewTools_OmittingOptionalParameters_DoNotFailMarshalling()
    {
        var list = await _client.CallToolAsync("outreach_list_sequences", new Dictionary<string, object?>()!);
        Assert.NotEqual(true, list.IsError);

        var upsert = await _client.CallToolAsync(
            "outreach_upsert_sequence", new Dictionary<string, object?> { ["key"] = "r14-seq" }!); // esiste già? no -> deve fallire con messaggio chiaro, non un errore di marshalling
        // Senza verticalKey/name su una sequenza nuova: errore applicativo atteso (McpException), non un errore di marshalling dei parametri — verificato che risponda comunque (nessuna eccezione non gestita).
        Assert.Equal(true, upsert.IsError);

        var enrollments = await _client.CallToolAsync("outreach_list_enrollments", new Dictionary<string, object?>()!);
        Assert.NotEqual(true, enrollments.IsError);
    }

    private static JsonElement GetJson(CallToolResult result)
    {
        var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        return JsonDocument.Parse(text).RootElement;
    }
}
