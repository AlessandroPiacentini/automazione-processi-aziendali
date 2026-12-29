using System.Text.Json;
using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace GECO.CRM.IntegrationTests.Mcp;

/// <summary>T12.4 — idempotenza di outreach_queue_send e outreach_start_run (G12).</summary>
public class IdempotencyMcpToolsTests : IAsyncLifetime
{
    private const string TestToken = "test-mcp-token-idempotency";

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

    private async Task<Guid> SeedContactAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var contactRepository = scope.ServiceProvider.GetRequiredService<IContactRepository>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

        var contact = Contact.Create("Continuafin", "Liborio Serra", "AD", "factoring", ContactSource.LinkedIn);
        contact.UpdateEmail("liborio.serra@example-test.invalid", EmailSource.Manuale);
        await contactRepository.AddAsync(contact);
        await unitOfWork.SaveChangesAsync();
        return contact.Id;
    }

    [Fact]
    public async Task QueueSend_CalledTwiceIdentically_ReturnsSameJob_SecondCreatedFalse()
    {
        var contactId = await SeedContactAsync();
        var args = new Dictionary<string, object?> { ["contactId"] = contactId.ToString(), ["templateKey"] = "ricerca-01" }!;

        var first = await _client.CallToolAsync("outreach_queue_send", args);
        var second = await _client.CallToolAsync("outreach_queue_send", args);

        Assert.NotEqual(true, first.IsError);
        Assert.NotEqual(true, second.IsError);
        var firstJson = GetJson(first);
        var secondJson = GetJson(second);

        Assert.True(firstJson.GetProperty("created").GetBoolean());
        Assert.False(secondJson.GetProperty("created").GetBoolean());
        Assert.Equal(firstJson.GetProperty("id").GetString(), secondJson.GetProperty("id").GetString());

        using var scope = _factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<CrmDbContext>();
        Assert.Equal(1, await dbContext.SendJobs.CountAsync(j => j.ContactId == contactId));
    }

    [Fact]
    public async Task QueueSend_ExplicitIdempotencyKey_IsHonoredAndReturned()
    {
        var contactId = await SeedContactAsync();
        var key = $"custom-key-{Guid.NewGuid()}";

        var result = await _client.CallToolAsync(
            "outreach_queue_send",
            new Dictionary<string, object?> { ["contactId"] = contactId.ToString(), ["templateKey"] = "ricerca-01", ["idempotencyKey"] = key }!);

        Assert.NotEqual(true, result.IsError);
        Assert.Equal(key, GetJson(result).GetProperty("idempotencyKey").GetString());
    }

    [Fact]
    public async Task StartRun_CalledTwiceWithSameIdempotencyKey_ResumesSameRun()
    {
        var key = $"resume-key-{Guid.NewGuid()}";
        var args = new Dictionary<string, object?> { ["runType"] = "Sourcing", ["role"] = "Sourcer", ["idempotencyKey"] = key }!;

        var first = await _client.CallToolAsync("outreach_start_run", args);
        var second = await _client.CallToolAsync("outreach_start_run", args);

        Assert.NotEqual(true, first.IsError);
        Assert.NotEqual(true, second.IsError);
        Assert.Equal(GetJson(first).GetProperty("id").GetString(), GetJson(second).GetProperty("id").GetString());

        using var scope = _factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<CrmDbContext>();
        Assert.Equal(1, await dbContext.AgentRuns.CountAsync(r => r.IdempotencyKey == key));
    }

    [Fact]
    public async Task StartRun_WithoutIdempotencyKey_AlwaysCreatesNewRun()
    {
        var args = new Dictionary<string, object?> { ["runType"] = "Sourcing", ["role"] = "Sourcer" }!;

        var first = await _client.CallToolAsync("outreach_start_run", args);
        var second = await _client.CallToolAsync("outreach_start_run", args);

        Assert.NotEqual(true, first.IsError);
        Assert.NotEqual(true, second.IsError);
        Assert.NotEqual(GetJson(first).GetProperty("id").GetString(), GetJson(second).GetProperty("id").GetString());
    }

    private static JsonElement GetJson(CallToolResult result)
    {
        var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        return JsonDocument.Parse(text).RootElement;
    }
}
