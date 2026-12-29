using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace GECO.CRM.IntegrationTests.Mcp;

/// <summary>T13.3 — <see cref="IEmailVerifier"/> è sostituito da <see cref="DeterministicFakeEmailVerifier"/> nel factory: mai rete reale in questi test.</summary>
public class EmailVerificationMcpToolsTests : IAsyncLifetime
{
    private const string TestToken = "test-mcp-token-email-verification";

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

    private async Task<string> CreateContactAsync(string email, string fullName = "Mario Rossi")
    {
        var result = await _client.CallToolAsync(
            "outreach_upsert_contact",
            new Dictionary<string, object?>
            {
                ["fullName"] = fullName, ["source"] = "RicercaMail", ["email"] = email
            }!);
        Assert.NotEqual(true, result.IsError);
        return GetJson(result).GetProperty("id").GetString()!;
    }

    [Fact]
    public async Task VerifyEmail_ValidResult_UpdatesEmailStatus()
    {
        var contactId = await CreateContactAsync("mario.rossi@example-test.invalid");

        var result = await _client.CallToolAsync(
            "outreach_verify_email", new Dictionary<string, object?> { ["contactId"] = contactId }!);

        Assert.NotEqual(true, result.IsError);
        var json = GetJson(result);
        Assert.Equal("Valid", json.GetProperty("status").GetString());
        Assert.Equal("Verificata", json.GetProperty("newEmailStatus").GetString());
    }

    [Fact]
    public async Task VerifyEmail_InvalidResult_MarksNonValida()
    {
        var contactId = await CreateContactAsync("bad.mario@example-test.invalid");

        var result = await _client.CallToolAsync(
            "outreach_verify_email", new Dictionary<string, object?> { ["contactId"] = contactId }!);

        Assert.NotEqual(true, result.IsError);
        var json = GetJson(result);
        Assert.Equal("Invalid", json.GetProperty("status").GetString());
        Assert.Equal("NonValida", json.GetProperty("newEmailStatus").GetString());
    }

    [Fact]
    public async Task VerifyEmail_ContactWithoutEmail_IsError()
    {
        var result = await _client.CallToolAsync(
            "outreach_upsert_contact", new Dictionary<string, object?> { ["fullName"] = "Senza Email", ["source"] = "RicercaMail" }!);
        var contactId = GetJson(result).GetProperty("id").GetString()!;

        var verifyResult = await _client.CallToolAsync(
            "outreach_verify_email", new Dictionary<string, object?> { ["contactId"] = contactId }!);

        Assert.Equal(true, verifyResult.IsError);
    }

    [Fact]
    public async Task BulkVerify_LimitTenOfFiftyCandidates_VerifiesExactlyTen()
    {
        for (var i = 0; i < 50; i++)
        {
            var email = $"persona{i}@example-test.invalid";
            var upsert = await _client.CallToolAsync(
                "outreach_upsert_contact",
                new Dictionary<string, object?> { ["fullName"] = $"Persona {i}", ["source"] = "RicercaMail", ["email"] = email }!);
            var contactId = GetJson(upsert).GetProperty("id").GetString()!;
            // outreach_upsert_contact non forza mai Probabile esplicitamente sopra a Verificata/Consegnata di test precedenti:
            // qui il default di Contact.UpdateEmail (Probabile) è esattamente lo stato che serve al candidato.
            _ = contactId;
        }

        var result = await _client.CallToolAsync(
            "outreach_bulk_verify", new Dictionary<string, object?> { ["limit"] = 10 }!);

        Assert.NotEqual(true, result.IsError);
        var json = GetJson(result);
        Assert.Equal(10, json.GetProperty("verifiedCount").GetInt32());
        Assert.Equal(10, json.GetProperty("results").GetArrayLength());
    }

    [Fact]
    public async Task GetDomainPattern_NeverComputed_ReturnsNull()
    {
        var result = await _client.CallToolAsync(
            "outreach_get_domain_pattern", new Dictionary<string, object?> { ["domain"] = "mai-calcolato.invalid" }!);

        Assert.NotEqual(true, result.IsError);
        // Un tool che restituisce C# null non produce un blocco di testo "null": nessun content block.
        Assert.Empty(result.Content);
    }

    [Fact]
    public async Task DeduceEmail_UnknownDomain_WritesNothing_ReturnsNullEmail()
    {
        var result = await _client.CallToolAsync(
            "outreach_deduce_email",
            new Dictionary<string, object?> { ["fullName"] = "Mario Rossi", ["domain"] = "mai-visto.invalid" }!);

        Assert.NotEqual(true, result.IsError);
        var json = GetJson(result);
        Assert.False(json.TryGetProperty("email", out var emailProp) && emailProp.ValueKind != JsonValueKind.Null);
        Assert.Equal("DaReperire", json.GetProperty("status").GetString());
    }

    // R14: tutti e 4 i tool nuovi invocati con i soli parametri obbligatori (opzionali OMESSI, non null).
    [Fact]
    public async Task NewTools_OmittingOptionalParameters_DoNotFailMarshalling()
    {
        var contactId = await CreateContactAsync("r14@example-test.invalid");

        var verify = await _client.CallToolAsync(
            "outreach_verify_email", new Dictionary<string, object?> { ["contactId"] = contactId }!);
        Assert.NotEqual(true, verify.IsError);

        var bulk = await _client.CallToolAsync("outreach_bulk_verify", new Dictionary<string, object?>()!);
        Assert.NotEqual(true, bulk.IsError);

        var pattern = await _client.CallToolAsync(
            "outreach_get_domain_pattern", new Dictionary<string, object?> { ["domain"] = "example-test.invalid" }!);
        Assert.NotEqual(true, pattern.IsError);

        var deduce = await _client.CallToolAsync(
            "outreach_deduce_email",
            new Dictionary<string, object?> { ["fullName"] = "Mario Rossi", ["domain"] = "example-test.invalid" }!);
        Assert.NotEqual(true, deduce.IsError);
    }

    private static JsonElement GetJson(CallToolResult result)
    {
        var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        return JsonDocument.Parse(text).RootElement;
    }
}
