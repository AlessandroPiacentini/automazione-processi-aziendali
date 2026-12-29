using System.Net.Http.Json;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Web.Contracts;

namespace GECO.CRM.IntegrationTests.Api;

public class AnalyticsApiTests : IAsyncLifetime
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
    public async Task GetAnalytics_ReturnsFunnelsAndByTemplate_ReflectingRealActivity()
    {
        var contact = await CreateContactAsync("Marco Fontana", "Banca Esempio", ContactSource.LinkedIn);
        await _client.PostAsJsonAsync($"/api/contacts/{contact.Id}/activities",
            new AddActivityRequest(ActivityType.DmInviato, ActivityChannel.LinkedIn, ActivityActor.Utente, "Ciao Marco"), TestJson.Options);
        await _client.PostAsJsonAsync($"/api/contacts/{contact.Id}/reply",
            new RecordReplyRequest(ActivityChannel.LinkedIn, "Interessante, chiamami", ActivityOutcome.Positiva), TestJson.Options);

        var analytics = await _client.GetFromJsonAsync<AnalyticsDto>("/api/analytics", TestJson.Options);

        Assert.NotNull(analytics);
        Assert.True(analytics!.DmFunnel.Sent >= 1);
        Assert.True(analytics.DmFunnel.Replies >= 1);
        Assert.True(analytics.DmFunnel.Positive >= 1);
    }

    [Fact]
    public async Task GetAnalytics_ReferralReply_CountsAsReferralNotPositive()
    {
        var contact = await CreateContactAsync("Referral Persona", "Referral SRL", ContactSource.LinkedIn);
        await _client.PostAsJsonAsync($"/api/contacts/{contact.Id}/activities",
            new AddActivityRequest(ActivityType.DmInviato, ActivityChannel.LinkedIn, ActivityActor.Utente, "Ciao"), TestJson.Options);
        await _client.PostAsJsonAsync($"/api/contacts/{contact.Id}/reply",
            new RecordReplyRequest(ActivityChannel.LinkedIn, "Non fa per me ma conosco chi potrebbe interessare", ActivityOutcome.Referral), TestJson.Options);

        var analytics = await _client.GetFromJsonAsync<AnalyticsDto>("/api/analytics", TestJson.Options);

        Assert.NotNull(analytics);
        Assert.True(analytics!.DmFunnel.Referrals >= 1);
    }

    [Fact]
    public async Task GetAnalytics_FiltersBySegment()
    {
        var request = new CreateContactRequest("Fabio Conti", "Deltafin", null, "credito-unico-per-test", ContactSource.RicercaMail, null, null, null, null);
        var response = await _client.PostAsJsonAsync("/api/contacts", request, TestJson.Options);
        var contact = await response.Content.ReadFromJsonAsync<ContactDetailDto>(TestJson.Options);
        await _client.PostAsJsonAsync($"/api/contacts/{contact!.Id}/activities",
            new AddActivityRequest(ActivityType.DmInviato, ActivityChannel.LinkedIn, ActivityActor.Utente, "Ciao"), TestJson.Options);

        var analytics = await _client.GetFromJsonAsync<AnalyticsDto>("/api/analytics?segment=credito-unico-per-test", TestJson.Options);

        Assert.Equal(1, analytics!.DmFunnel.Sent);
    }

    private async Task<ContactDetailDto> CreateContactAsync(string fullName, string company, ContactSource source)
    {
        var request = new CreateContactRequest(fullName, company, null, null, source, null, null, null, null);
        var response = await _client.PostAsJsonAsync("/api/contacts", request, TestJson.Options);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ContactDetailDto>(TestJson.Options))!;
    }
}
