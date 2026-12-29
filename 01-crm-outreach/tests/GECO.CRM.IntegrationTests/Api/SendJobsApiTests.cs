using System.Net;
using System.Net.Http.Json;
using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Web.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace GECO.CRM.IntegrationTests.Api;

public class SendJobsApiTests : IAsyncLifetime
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
    public async Task CreateSendJob_ForExistingContact_ReturnsCreated()
    {
        var contactId = await SeedContactAsync(unsubscribed: false);

        var response = await _client.PostAsJsonAsync("/api/sendjobs", new CreateSendJobRequest(contactId, "ricerca-01", null), TestJson.Options);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var job = await response.Content.ReadFromJsonAsync<SendJobDto>(TestJson.Options);
        Assert.Equal(contactId, job!.ContactId);
        Assert.Equal(SendStatus.InCoda, job.Status);
    }

    [Fact]
    public async Task CreateSendJob_UnknownContact_ReturnsNotFound()
    {
        var response = await _client.PostAsJsonAsync("/api/sendjobs", new CreateSendJobRequest(Guid.NewGuid(), "ricerca-01", null), TestJson.Options);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task CreateSendJob_UnsubscribedContact_ReturnsConflict()
    {
        var contactId = await SeedContactAsync(unsubscribed: true);

        var response = await _client.PostAsJsonAsync("/api/sendjobs", new CreateSendJobRequest(contactId, "ricerca-01", null), TestJson.Options);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    private async Task<Guid> SeedContactAsync(bool unsubscribed)
    {
        using var scope = _factory.Services.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IContactRepository>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

        var contact = Contact.Create("Betacredit", "Giulio Marini", "Direttore Amministrativo", "factoring", ContactSource.RicercaMail);
        if (unsubscribed)
        {
            contact.Unsubscribe();
        }

        await repository.AddAsync(contact);
        await unitOfWork.SaveChangesAsync();

        return contact.Id;
    }
}
