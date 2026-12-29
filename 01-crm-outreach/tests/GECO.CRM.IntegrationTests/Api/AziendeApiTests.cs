using System.Net;
using System.Net.Http.Json;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Web.Contracts;

namespace GECO.CRM.IntegrationTests.Api;

public class AziendeApiTests : IAsyncLifetime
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

    private async Task<Guid> CreateVerticalAsync(string key = "dogane")
    {
        var response = await _client.PostAsJsonAsync("/api/verticals", new CreateVerticalRequest(key, key), TestJson.Options);
        var created = await response.Content.ReadFromJsonAsync<VerticalDto>(TestJson.Options);
        return created!.Id;
    }

    [Fact]
    public async Task CreateAzienda_ThenGet_ReturnsIt()
    {
        var verticalId = await CreateVerticalAsync();

        var response = await _client.PostAsJsonAsync(
            "/api/aziende",
            new CreateAziendaRequest(verticalId, "Spedizioni Adriatiche", "LinkedIn", null, "Ancona", null, null, null, null, null),
            TestJson.Options);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var created = await response.Content.ReadFromJsonAsync<AziendaDto>(TestJson.Options);
        Assert.Equal("Spedizioni Adriatiche", created!.Name);
        Assert.Equal(AziendaStatus.Candidata, created.Status);

        var getResponse = await _client.GetAsync($"/api/aziende/{created.Id}");
        Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);
    }

    [Fact]
    public async Task CreateAzienda_UnknownVertical_ReturnsNotFound()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/aziende",
            new CreateAziendaRequest(Guid.NewGuid(), "Spedizioni Adriatiche", "LinkedIn", null, null, null, null, null, null, null),
            TestJson.Options);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task CreateAzienda_MissingFields_ReturnsValidationProblem()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/aziende",
            new CreateAziendaRequest(Guid.NewGuid(), "", "", null, null, null, null, null, null, null),
            TestJson.Options);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PatchAzienda_Qualify_UpdatesFitScoreAndStatus()
    {
        var verticalId = await CreateVerticalAsync();
        var createResponse = await _client.PostAsJsonAsync(
            "/api/aziende",
            new CreateAziendaRequest(verticalId, "Spedizioni Adriatiche", "LinkedIn", null, null, null, null, null, null, null),
            TestJson.Options);
        var created = await createResponse.Content.ReadFromJsonAsync<AziendaDto>(TestJson.Options);

        var patch = new UpdateAziendaRequest(null, null, null, null, null, null, null, null, 80, "annunci aperti da 4 mesi", null, null);
        var response = await _client.PatchAsJsonAsync($"/api/aziende/{created!.Id}", patch, TestJson.Options);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var updated = await response.Content.ReadFromJsonAsync<AziendaDto>(TestJson.Options);
        Assert.Equal(80, updated!.FitScore);
        Assert.Equal(AziendaStatus.Qualificata, updated.Status);
    }

    [Fact]
    public async Task PatchAzienda_Discard_UpdatesStatusAndReason()
    {
        var verticalId = await CreateVerticalAsync();
        var createResponse = await _client.PostAsJsonAsync(
            "/api/aziende",
            new CreateAziendaRequest(verticalId, "Spedizioni Adriatiche", "LinkedIn", null, null, null, null, null, null, null),
            TestJson.Options);
        var created = await createResponse.Content.ReadFromJsonAsync<AziendaDto>(TestJson.Options);

        var patch = new UpdateAziendaRequest(null, null, null, null, null, null, null, null, null, null, "già cliente di un concorrente", null);
        var response = await _client.PatchAsJsonAsync($"/api/aziende/{created!.Id}", patch, TestJson.Options);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var updated = await response.Content.ReadFromJsonAsync<AziendaDto>(TestJson.Options);
        Assert.Equal(AziendaStatus.Scartata, updated!.Status);
        Assert.Equal("già cliente di un concorrente", updated.DiscardReason);
    }

    [Fact]
    public async Task PatchAzienda_UnknownId_ReturnsNotFound()
    {
        var patch = new UpdateAziendaRequest(null, null, null, null, null, null, null, null, null, null, null, null);
        var response = await _client.PatchAsJsonAsync($"/api/aziende/{Guid.NewGuid()}", patch, TestJson.Options);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task SearchAziende_FiltersByVerticalId()
    {
        var cqsId = await CreateVerticalAsync("cqs");
        var doganeId = await CreateVerticalAsync("dogane");
        await _client.PostAsJsonAsync("/api/aziende", new CreateAziendaRequest(cqsId, "Azienda CQS", "LinkedIn", null, null, null, null, null, null, null), TestJson.Options);
        await _client.PostAsJsonAsync("/api/aziende", new CreateAziendaRequest(doganeId, "Azienda Dogane", "LinkedIn", null, null, null, null, null, null, null), TestJson.Options);

        var response = await _client.GetAsync($"/api/aziende?verticalId={cqsId}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync<PagedResult<AziendaDto>>(TestJson.Options);
        var item = Assert.Single(result!.Items);
        Assert.Equal("Azienda CQS", item.Name);
    }
}
