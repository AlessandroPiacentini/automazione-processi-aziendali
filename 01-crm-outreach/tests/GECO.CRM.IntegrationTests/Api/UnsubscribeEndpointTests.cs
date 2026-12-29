using System.Net;
using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GECO.CRM.IntegrationTests.Api;

/// <summary>
/// Copre l'acceptance T5.4: il link di disiscrizione nel footer email deve funzionare per chi lo
/// clicca senza essere loggato nel portale (usa <see cref="UnauthenticatedCrmWebApplicationFactory"/>,
/// non l'autenticazione bypassata di <see cref="CrmWebApplicationFactory"/>).
/// </summary>
public class UnsubscribeEndpointTests : IAsyncLifetime
{
    private UnauthenticatedCrmWebApplicationFactory _factory = null!;
    private HttpClient _client = null!;

    public Task InitializeAsync()
    {
        _factory = new UnauthenticatedCrmWebApplicationFactory();
        _client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        _client.Dispose();
        _factory.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Unsubscribe_KnownContact_SetsUnsubscribedFlag_WithoutRequiringLogin()
    {
        var contactId = await SeedContactAsync();

        var response = await _client.GetAsync($"/unsubscribe/{contactId}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(await IsUnsubscribedAsync(contactId));
    }

    [Fact]
    public async Task Unsubscribe_CalledTwice_IsIdempotent()
    {
        var contactId = await SeedContactAsync();

        var first = await _client.GetAsync($"/unsubscribe/{contactId}");
        var second = await _client.GetAsync($"/unsubscribe/{contactId}");

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.True(await IsUnsubscribedAsync(contactId));
    }

    [Fact]
    public async Task Unsubscribe_UnknownContact_ReturnsNotFound()
    {
        var response = await _client.GetAsync($"/unsubscribe/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private async Task<Guid> SeedContactAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IContactRepository>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

        var contact = Contact.Create("Betacredit", "Giulio Marini", "Direttore Amministrativo", "factoring", ContactSource.RicercaMail);
        await repository.AddAsync(contact);
        await unitOfWork.SaveChangesAsync();

        return contact.Id;
    }

    private async Task<bool> IsUnsubscribedAsync(Guid contactId)
    {
        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<GECO.CRM.Infrastructure.Persistence.CrmDbContext>();
        var contact = await context.Contacts.AsNoTracking().SingleAsync(c => c.Id == contactId);
        return contact.Unsubscribed;
    }
}
