using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

namespace GECO.CRM.IntegrationTests.Api;

public class AuthenticationTests : IAsyncLifetime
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
    public async Task UnauthenticatedRequest_ToHomePage_RedirectsToOidcChallenge()
    {
        var response = await _client.GetAsync("/");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("auth.example.com", response.Headers.Location!.ToString());
    }

    [Fact]
    public async Task UnauthenticatedRequest_ToApi_IsNotServed()
    {
        var response = await _client.GetAsync("/api/contacts");

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
    }
}

public class AuthenticatedAccessTests : IAsyncLifetime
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
    public async Task AuthenticatedRequest_ToHomePage_Succeeds()
    {
        var response = await _client.GetAsync("/");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task AuthenticatedRequest_ToApi_Succeeds()
    {
        var response = await _client.GetAsync("/api/contacts");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
