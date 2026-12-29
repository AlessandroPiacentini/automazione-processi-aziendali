using System.Net;
using System.Net.Http.Json;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Web.Contracts;

namespace GECO.CRM.IntegrationTests.Api;

public class ContactsApiTests : IAsyncLifetime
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
    public async Task CreateContact_ThenGet_ReturnsDetailWithEmptyTimeline()
    {
        var request = new CreateContactRequest("Tommaso Verdini", "Alfafinance", "Responsabile AML e Compliance", "factoring", ContactSource.LinkedIn, null, null, null, null);

        var createResponse = await _client.PostAsJsonAsync("/api/contacts", request, TestJson.Options);
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);

        var created = await createResponse.Content.ReadFromJsonAsync<ContactDetailDto>(TestJson.Options);
        Assert.NotNull(created);
        Assert.NotEqual(Guid.Empty, created!.Id);
        Assert.Equal(EmailStatus.DaReperire, created.EmailStatus);
        Assert.Equal(Stage.Nuovo, created.Stage);
        Assert.Empty(created.Activities);

        var getResponse = await _client.GetAsync($"/api/contacts/{created.Id}");
        Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);
        var fetched = await getResponse.Content.ReadFromJsonAsync<ContactDetailDto>(TestJson.Options);
        Assert.Equal("Alfafinance", fetched!.Company);
    }

    [Fact]
    public async Task GetContact_UnknownId_ReturnsNotFound()
    {
        var response = await _client.GetAsync($"/api/contacts/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task CreateContact_MissingFullName_ReturnsValidationProblem()
    {
        var request = new CreateContactRequest("", "Alfafinance", null, null, ContactSource.LinkedIn, null, null, null, null);

        var response = await _client.PostAsJsonAsync("/api/contacts", request, TestJson.Options);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PatchContact_UpdatesFieldsAndStage()
    {
        var created = await CreateContactAsync("Giulio Marini", "Betacredit", ContactSource.RicercaMail);

        var patch = new UpdateContactRequest(null, null, "Direttore Amministrativo", "+39 02 1234567", null, null, null, null, null, null, Stage.Contattato, null, null, null);
        var patchResponse = await _client.PatchAsJsonAsync($"/api/contacts/{created.Id}", patch, TestJson.Options);
        Assert.Equal(HttpStatusCode.OK, patchResponse.StatusCode);

        var updated = await patchResponse.Content.ReadFromJsonAsync<ContactDetailDto>(TestJson.Options);
        Assert.Equal("Direttore Amministrativo", updated!.Role);
        Assert.Equal("+39 02 1234567", updated.Phone);
        Assert.Equal(Stage.Contattato, updated.Stage);
    }

    [Fact]
    public async Task PatchContact_SetsEmailStatus_ToDistinguishVerifiedFromDeduced()
    {
        var created = await CreateContactAsync("Elena Bianchi", "Omegafin", ContactSource.RicercaMail);
        Assert.Equal(EmailStatus.DaReperire, created.EmailStatus);

        var patch = new UpdateContactRequest(
            Company: null, FullName: null, Role: null, Phone: null, Segment: null, LinkedInUrl: null,
            Owner: null, TemplateKey: null, TemplateVariant: null, Consent: null, Stage: null,
            Email: null, EmailSource: null, EmailStatus: GECO.CRM.Domain.Enums.EmailStatus.Verificata);
        var patchResponse = await _client.PatchAsJsonAsync($"/api/contacts/{created.Id}", patch, TestJson.Options);

        Assert.Equal(HttpStatusCode.OK, patchResponse.StatusCode);
        var updated = await patchResponse.Content.ReadFromJsonAsync<ContactDetailDto>(TestJson.Options);
        Assert.Equal(EmailStatus.Verificata, updated!.EmailStatus);
    }

    [Fact]
    public async Task RecordCallOutcome_Vinto_UpdatesStageAndAddsActivity()
    {
        var created = await CreateContactAsync("Liborio Serra", "Continuafin", ContactSource.LinkedIn);

        var request = new RecordCallOutcomeRequest(Stage.Vinto, "Confermato interesse post-CdA");
        var response = await _client.PostAsJsonAsync($"/api/contacts/{created.Id}/call-outcome", request, TestJson.Options);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = await response.Content.ReadFromJsonAsync<ContactDetailDto>(TestJson.Options);
        Assert.Equal(Stage.Vinto, updated!.Stage);
        Assert.Contains(updated.Activities, a => a.Type == ActivityType.EsitoCall && a.Text == "Confermato interesse post-CdA");
    }

    [Fact]
    public async Task RecordCallOutcome_InvalidOutcome_ReturnsValidationProblem()
    {
        var created = await CreateContactAsync("Stefano Galli", "Prestiesempio", ContactSource.LinkedIn);

        var request = new RecordCallOutcomeRequest(Stage.Nuovo, "nota qualsiasi");
        var response = await _client.PostAsJsonAsync($"/api/contacts/{created.Id}/call-outcome", request, TestJson.Options);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task RecordCallOutcome_EmptyNote_ReturnsValidationProblem()
    {
        var created = await CreateContactAsync("Elena Bianchi", "Omegafin", ContactSource.RicercaMail);

        var request = new RecordCallOutcomeRequest(Stage.Perso, "");
        var response = await _client.PostAsJsonAsync($"/api/contacts/{created.Id}/call-outcome", request, TestJson.Options);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task RecordReply_Email_SetsStageAndOutcome()
    {
        var created = await CreateContactAsync("Elena Bianchi", "Omegafin", ContactSource.RicercaMail);

        var request = new RecordReplyRequest(ActivityChannel.Email, "Interessati, fissiamo una demo", ActivityOutcome.Positiva);
        var response = await _client.PostAsJsonAsync($"/api/contacts/{created.Id}/reply", request, TestJson.Options);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = await response.Content.ReadFromJsonAsync<ContactDetailDto>(TestJson.Options);
        Assert.Equal(Stage.Risposto, updated!.Stage);
        var activity = Assert.Single(updated.Activities, a => a.Type == ActivityType.EmailRisposta);
        Assert.Equal(ActivityOutcome.Positiva, activity.Outcome);
    }

    [Fact]
    public async Task RecordReply_LinkedIn_RegistersDmReply()
    {
        var created = await CreateContactAsync("Marco Fontana", "Banca Esempio", ContactSource.LinkedIn);

        var request = new RecordReplyRequest(ActivityChannel.LinkedIn, "Sì, chiamami pure", ActivityOutcome.Positiva);
        var response = await _client.PostAsJsonAsync($"/api/contacts/{created.Id}/reply", request, TestJson.Options);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = await response.Content.ReadFromJsonAsync<ContactDetailDto>(TestJson.Options);
        Assert.Contains(updated!.Activities, a => a.Type == ActivityType.DmRisposta && a.Outcome == ActivityOutcome.Positiva);
    }

    [Fact]
    public async Task RecordReply_InvalidChannel_ReturnsValidationProblem()
    {
        var created = await CreateContactAsync("Fabio Conti", "Deltafin", ContactSource.RicercaMail);

        var request = new RecordReplyRequest(ActivityChannel.Manuale, "testo", null);
        var response = await _client.PostAsJsonAsync($"/api/contacts/{created.Id}/reply", request, TestJson.Options);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task RecordCall_WithoutEsito_SchedulesCall()
    {
        var created = await CreateContactAsync("Tessa Moretti", "Zetacredit", ContactSource.LinkedIn);
        var when = new DateTime(2026, 9, 1, 10, 0, 0, DateTimeKind.Utc);

        var request = new RecordCallRequest(when, null, "conferma su LinkedIn");
        var response = await _client.PostAsJsonAsync($"/api/contacts/{created.Id}/call", request, TestJson.Options);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = await response.Content.ReadFromJsonAsync<ContactDetailDto>(TestJson.Options);
        Assert.Equal(Stage.CallFissata, updated!.Stage);
        Assert.Contains(updated.Activities, a => a.Type == ActivityType.CallFissata && a.ScheduledAt == when);
    }

    [Fact]
    public async Task RecordCall_WithEsitoNoShow_KeepsStageCallFissata()
    {
        var created = await CreateContactAsync("Vincenzo Marchetti", "Kappassicura Assicurazioni", ContactSource.LinkedIn);

        var request = new RecordCallRequest(null, CallEsito.NoShow, "non si è presentato, da ricontattare");
        var response = await _client.PostAsJsonAsync($"/api/contacts/{created.Id}/call", request, TestJson.Options);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = await response.Content.ReadFromJsonAsync<ContactDetailDto>(TestJson.Options);
        Assert.Equal(Stage.CallFissata, updated!.Stage);
        Assert.Contains(updated.Activities, a => a.Type == ActivityType.EsitoCall && a.CallEsito == CallEsito.NoShow);
    }

    [Fact]
    public async Task RecordCall_WithEsitoVinta_ClosesStageVinto()
    {
        var created = await CreateContactAsync("Paola Russo", "Gammafin", ContactSource.RicercaMail);

        var request = new RecordCallRequest(null, CallEsito.Vinta, "chiuso, procede con preventivo");
        var response = await _client.PostAsJsonAsync($"/api/contacts/{created.Id}/call", request, TestJson.Options);

        var updated = await response.Content.ReadFromJsonAsync<ContactDetailDto>(TestJson.Options);
        Assert.Equal(Stage.Vinto, updated!.Stage);
    }

    [Fact]
    public async Task PatchContact_UnknownId_ReturnsNotFound()
    {
        var patch = new UpdateContactRequest("X", null, null, null, null, null, null, null, null, null, null, null, null, null);
        var response = await _client.PatchAsJsonAsync($"/api/contacts/{Guid.NewGuid()}", patch, TestJson.Options);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task AddActivity_AppearsInTimeline()
    {
        var created = await CreateContactAsync("Fabio Conti", "Deltafin", ContactSource.RicercaMail);

        var activityRequest = new AddActivityRequest(ActivityType.Nota, ActivityChannel.Manuale, ActivityActor.Utente, "Richiamare a settembre");
        var addResponse = await _client.PostAsJsonAsync($"/api/contacts/{created.Id}/activities", activityRequest, TestJson.Options);
        Assert.Equal(HttpStatusCode.Created, addResponse.StatusCode);

        var getResponse = await _client.GetAsync($"/api/contacts/{created.Id}");
        var fetched = await getResponse.Content.ReadFromJsonAsync<ContactDetailDto>(TestJson.Options);
        var activity = Assert.Single(fetched!.Activities);
        Assert.Equal(ActivityType.Nota, activity.Type);
        Assert.Equal("Richiamare a settembre", activity.Text);
    }

    [Fact]
    public async Task AddActivity_UnknownContact_ReturnsNotFound()
    {
        var request = new AddActivityRequest(ActivityType.Nota, ActivityChannel.Manuale, ActivityActor.Utente, "test");
        var response = await _client.PostAsJsonAsync($"/api/contacts/{Guid.NewGuid()}/activities", request, TestJson.Options);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task SearchContacts_FiltersByStageAndText()
    {
        var a = await CreateContactAsync("Tessa Moretti", "Zetacredit", ContactSource.LinkedIn);
        var b = await CreateContactAsync("Vincenzo Marchetti", "Kappassicura Assicurazioni", ContactSource.LinkedIn);

        await _client.PatchAsJsonAsync($"/api/contacts/{a.Id}", new UpdateContactRequest(null, null, null, null, null, null, null, null, null, null, Stage.Contattato, null, null, null), TestJson.Options);

        var byStage = await _client.GetFromJsonAsync<PagedResult<ContactListItemDto>>("/api/contacts?stage=Contattato", TestJson.Options);
        Assert.Contains(byStage!.Items, c => c.Id == a.Id);
        Assert.DoesNotContain(byStage.Items, c => c.Id == b.Id);

        var byText = await _client.GetFromJsonAsync<PagedResult<ContactListItemDto>>("/api/contacts?q=Kappassicura", TestJson.Options);
        Assert.Contains(byText!.Items, c => c.Id == b.Id);
        Assert.DoesNotContain(byText.Items, c => c.Id == a.Id);
    }

    [Fact]
    public async Task SearchContacts_FiltersByLinkedInStatusSourceAndOwner()
    {
        var linkedInLead = await CreateContactAsync("Marco Fontana", "Banca Esempio", ContactSource.LinkedIn, owner: "Alessandro");
        var mailLead = await CreateContactAsync("Paola Russo", "Gammafin", ContactSource.RicercaMail, owner: "Marco");

        var bySource = await _client.GetFromJsonAsync<PagedResult<ContactListItemDto>>("/api/contacts?source=LinkedIn", TestJson.Options);
        Assert.Contains(bySource!.Items, c => c.Id == linkedInLead.Id);
        Assert.DoesNotContain(bySource.Items, c => c.Id == mailLead.Id);

        var byOwner = await _client.GetFromJsonAsync<PagedResult<ContactListItemDto>>("/api/contacts?owner=Marco", TestJson.Options);
        Assert.Contains(byOwner!.Items, c => c.Id == mailLead.Id);
        Assert.DoesNotContain(byOwner.Items, c => c.Id == linkedInLead.Id);

        var byLinkedInStatus = await _client.GetFromJsonAsync<PagedResult<ContactListItemDto>>("/api/contacts?linkedInStatus=NonInviato", TestJson.Options);
        Assert.Contains(byLinkedInStatus!.Items, c => c.Id == linkedInLead.Id);
        Assert.Contains(byLinkedInStatus.Items, c => c.Id == mailLead.Id);
    }

    private async Task<ContactDetailDto> CreateContactAsync(string fullName, string company, ContactSource source, string? owner = null)
    {
        var request = new CreateContactRequest(fullName, company, null, null, source, owner, null, null, null);
        var response = await _client.PostAsJsonAsync("/api/contacts", request, TestJson.Options);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ContactDetailDto>(TestJson.Options))!;
    }
}
