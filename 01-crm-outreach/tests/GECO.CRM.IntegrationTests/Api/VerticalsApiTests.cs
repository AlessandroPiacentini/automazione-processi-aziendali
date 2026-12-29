using System.Net;
using System.Net.Http.Json;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Web.Contracts;

namespace GECO.CRM.IntegrationTests.Api;

public class VerticalsApiTests : IAsyncLifetime
{
    private const string ValidPlaybookContent = """
        {
          "fonti": [{"nome": "a"}, {"nome": "b"}],
          "angoli": [{"id": "1", "prova": "prova uno"}, {"id": "2", "prova": "prova due"}],
          "soglie": {"cap_giornaliero": 25},
          "vincoli_normativi": []
        }
        """;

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
    public async Task CreateVertical_ThenGet_ReturnsIt()
    {
        var response = await _client.PostAsJsonAsync("/api/verticals", new CreateVerticalRequest("dogane", "Dogane"), TestJson.Options);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var created = await response.Content.ReadFromJsonAsync<VerticalDto>(TestJson.Options);
        Assert.Equal("dogane", created!.Key);
        Assert.Equal(VerticalStatus.Bozza, created.Status);

        var getResponse = await _client.GetAsync("/api/verticals/dogane");
        Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);
    }

    [Fact]
    public async Task CreateVertical_DuplicateKey_ReturnsConflict()
    {
        await _client.PostAsJsonAsync("/api/verticals", new CreateVerticalRequest("dogane", "Dogane"), TestJson.Options);

        var response = await _client.PostAsJsonAsync("/api/verticals", new CreateVerticalRequest("DOGANE", "Dogane bis"), TestJson.Options);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task CreateVertical_MissingFields_ReturnsValidationProblem()
    {
        var response = await _client.PostAsJsonAsync("/api/verticals", new CreateVerticalRequest("", ""), TestJson.Options);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task GetVertical_UnknownKey_ReturnsNotFound()
    {
        var response = await _client.GetAsync("/api/verticals/non-esiste");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task SavePlaybook_CalledTwice_ProducesV1AndV2_V1BecomesSuperseded_GetWithoutVersionReturnsV2()
    {
        await _client.PostAsJsonAsync("/api/verticals", new CreateVerticalRequest("dogane", "Dogane"), TestJson.Options);

        var v1Response = await _client.PostAsJsonAsync(
            "/api/verticals/dogane/playbook",
            new SavePlaybookRequest(ValidPlaybookContent, "bozza iniziale", "v1", null, null),
            TestJson.Options);
        Assert.Equal(HttpStatusCode.Created, v1Response.StatusCode);
        var v1 = await v1Response.Content.ReadFromJsonAsync<PlaybookDto>(TestJson.Options);
        Assert.Equal(1, v1!.Version);

        var v2Response = await _client.PostAsJsonAsync(
            "/api/verticals/dogane/playbook",
            new SavePlaybookRequest(ValidPlaybookContent, "aggiornamento angoli", "v2", null, null),
            TestJson.Options);
        Assert.Equal(HttpStatusCode.Created, v2Response.StatusCode);
        var v2 = await v2Response.Content.ReadFromJsonAsync<PlaybookDto>(TestJson.Options);
        Assert.Equal(2, v2!.Version);

        var v1Reloaded = await (await _client.GetAsync("/api/verticals/dogane/playbook?version=1")).Content.ReadFromJsonAsync<PlaybookDto>(TestJson.Options);
        Assert.True(v1Reloaded!.IsSuperseded);

        var activeResponse = await _client.GetAsync("/api/verticals/dogane/playbook");
        var active = await activeResponse.Content.ReadFromJsonAsync<PlaybookDto>(TestJson.Options);
        Assert.Equal(2, active!.Version);
        Assert.False(active.IsSuperseded);
    }

    [Fact]
    public async Task SavePlaybook_UnknownVertical_ReturnsNotFound()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/verticals/non-esiste/playbook",
            new SavePlaybookRequest(ValidPlaybookContent, "motivo", "v1", null, null),
            TestJson.Options);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetPlaybook_NoPlaybookYet_ReturnsNotFound()
    {
        await _client.PostAsJsonAsync("/api/verticals", new CreateVerticalRequest("dogane", "Dogane"), TestJson.Options);

        var response = await _client.GetAsync("/api/verticals/dogane/playbook");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
