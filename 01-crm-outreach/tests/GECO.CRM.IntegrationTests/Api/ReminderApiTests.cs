using System.Net;
using System.Net.Http.Json;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Web.Contracts;

namespace GECO.CRM.IntegrationTests.Api;

public class ReminderApiTests : IAsyncLifetime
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
    public async Task CreateReminder_ThenList_ReturnsItOpen()
    {
        var contact = await CreateContactAsync("Marco Fontana", "Banca Esempio");

        var request = new CreateReminderRequest(contact.Id, new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc), "Richiamare per preventivo", "Alessandro");
        var createResponse = await _client.PostAsJsonAsync("/api/reminders", request, TestJson.Options);
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        var created = await createResponse.Content.ReadFromJsonAsync<ReminderDto>(TestJson.Options);

        var list = await _client.GetFromJsonAsync<List<ReminderDto>>("/api/reminders", TestJson.Options);
        Assert.Contains(list!, r => r.Id == created!.Id && r.Status == ReminderStatus.Aperto);
    }

    [Fact]
    public async Task CreateReminder_UnknownContact_ReturnsNotFound()
    {
        var request = new CreateReminderRequest(Guid.NewGuid(), DateTime.UtcNow, "test", "Alessandro");
        var response = await _client.PostAsJsonAsync("/api/reminders", request, TestJson.Options);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task CloseReminder_MarksFatto_RemovesFromOpenList()
    {
        var contact = await CreateContactAsync("Paola Russo", "Gammafin");
        var created = await CreateReminderAsync(contact.Id, "Follow-up");

        var closeResponse = await _client.PatchAsJsonAsync($"/api/reminders/{created.Id}", new CloseReminderRequest(ReminderStatus.Fatto), TestJson.Options);
        Assert.Equal(HttpStatusCode.OK, closeResponse.StatusCode);

        var list = await _client.GetFromJsonAsync<List<ReminderDto>>("/api/reminders", TestJson.Options);
        Assert.DoesNotContain(list!, r => r.Id == created.Id);
    }

    [Fact]
    public async Task ListReminders_FiltersDueBefore()
    {
        var contact = await CreateContactAsync("Tessa Moretti", "Zetacredit");
        await CreateReminderAsync(contact.Id, "Scaduto", new DateTime(2026, 8, 5, 0, 0, 0, DateTimeKind.Utc));
        await CreateReminderAsync(contact.Id, "Lontano", new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));

        var list = await _client.GetFromJsonAsync<List<ReminderDto>>("/api/reminders?dueBefore=2026-08-31T00:00:00Z", TestJson.Options);

        var reminder = Assert.Single(list!);
        Assert.Equal("Scaduto", reminder.Text);
    }

    private async Task<ContactDetailDto> CreateContactAsync(string fullName, string company)
    {
        var request = new CreateContactRequest(fullName, company, null, null, ContactSource.LinkedIn, null, null, null, null);
        var response = await _client.PostAsJsonAsync("/api/contacts", request, TestJson.Options);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ContactDetailDto>(TestJson.Options))!;
    }

    private async Task<ReminderDto> CreateReminderAsync(Guid contactId, string text, DateTime? dueDate = null)
    {
        var request = new CreateReminderRequest(contactId, dueDate ?? DateTime.UtcNow, text, "Alessandro");
        var response = await _client.PostAsJsonAsync("/api/reminders", request, TestJson.Options);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ReminderDto>(TestJson.Options))!;
    }
}
