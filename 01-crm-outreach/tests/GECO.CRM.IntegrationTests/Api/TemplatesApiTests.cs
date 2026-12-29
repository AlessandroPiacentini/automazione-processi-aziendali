using System.Net;
using System.Net.Http.Json;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Web.Contracts;

namespace GECO.CRM.IntegrationTests.Api;

public class TemplatesApiTests : IAsyncLifetime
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
    public async Task CreateTemplate_ThenList_ReturnsIt()
    {
        var request = new CreateTemplateRequest("ricerca-01", "Una domanda su come gestite la cessione del quinto", "<p>Ciao {{FullName}}</p>", "decisori", TemplateVariant.Vertici);

        var createResponse = await _client.PostAsJsonAsync("/api/templates", request, TestJson.Options);
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);

        var listResponse = await _client.GetFromJsonAsync<List<EmailTemplateDto>>("/api/templates", TestJson.Options);
        Assert.Contains(listResponse!, t => t.Key == "ricerca-01");
    }

    [Fact]
    public async Task CreateTemplate_DuplicateKey_ReturnsConflict()
    {
        var request = new CreateTemplateRequest("ricerca-01", "Oggetto", "<p>Corpo</p>", null, TemplateVariant.Operations);
        await _client.PostAsJsonAsync("/api/templates", request, TestJson.Options);

        var secondResponse = await _client.PostAsJsonAsync("/api/templates", request, TestJson.Options);

        Assert.Equal(HttpStatusCode.Conflict, secondResponse.StatusCode);
    }

    [Fact]
    public async Task CreateTemplate_MissingRequiredFields_ReturnsValidationProblem()
    {
        var request = new CreateTemplateRequest("", "", "", null, TemplateVariant.It);
        var response = await _client.PostAsJsonAsync("/api/templates", request, TestJson.Options);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
