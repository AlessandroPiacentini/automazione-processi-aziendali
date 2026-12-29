using System.Net;
using System.Net.Http.Json;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Web.Contracts;

namespace GECO.CRM.IntegrationTests.Api;

public class StatsAndOpenApiTests : IAsyncLifetime
{
    private CrmWebApplicationFactory _factory = null!;
    private HttpClient _client = null!;

    public Task InitializeAsync()
    {
        _factory = new CrmWebApplicationFactory();
        _client = _factory.CreateClient();
        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        _client.Dispose();
        _factory.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task GetStats_ReflectsCreatedContacts()
    {
        await _client.PostAsJsonAsync("/api/contacts", new CreateContactRequest("Tessa Moretti", "Zetacredit", null, null, ContactSource.LinkedIn, null, null, null, null), TestJson.Options);
        await _client.PostAsJsonAsync("/api/contacts", new CreateContactRequest("Fabio Conti", "Deltafin", null, null, ContactSource.RicercaMail, null, null, null, null), TestJson.Options);

        var stats = await _client.GetFromJsonAsync<CampaignStatsDto>("/api/stats", TestJson.Options);

        Assert.Equal(2, stats!.TotalContacts);
        Assert.Equal(2, stats.ByStage["Nuovo"]);
        Assert.Equal(1, stats.BySource["LinkedIn"]);
        Assert.Equal(1, stats.BySource["RicercaMail"]);
    }

    [Fact]
    public async Task OpenApiDocument_IsAvailableInDevelopment()
    {
        var response = await _client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
