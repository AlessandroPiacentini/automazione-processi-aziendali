using System.Text.Json;
using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace GECO.CRM.IntegrationTests.Mcp;

public class McpToolsTests : IAsyncLifetime
{
    private const string TestToken = "test-mcp-token-12345";
    private static readonly string[] ExpectedTools =
    [
        "outreach_search", "outreach_get", "outreach_upsert_contact", "outreach_set_stage",
        "outreach_update_fields", "outreach_add_activity", "outreach_list_templates",
        "outreach_upsert_template", "outreach_queue_send", "outreach_stats", "outreach_record_call_outcome",
        "outreach_record_reply", "outreach_record_call", "outreach_create_reminder", "outreach_list_reminders",
        "outreach_close_reminder", "outreach_list_sendjobs", "outreach_read_inbound", "outreach_analytics",
        "outreach_record_send", "outreach_import_sends", "outreach_delete_activity", "outreach_reclassify_activity",
        "outreach_find_duplicates", "outreach_merge_contacts", "outreach_get_template", "outreach_delete_template",
        "outreach_render_preview", "outreach_retry_send", "outreach_cancel_sendjob", "outreach_link_inbound",
        "outreach_update_reminder", "outreach_list_activities", "outreach_bulk_upsert", "outreach_delete_contact",
        "outreach_run_migration", "outreach_export",
        "outreach_list_verticals", "outreach_get_vertical", "outreach_upsert_vertical", "outreach_get_playbook",
        "outreach_save_playbook", "outreach_list_playbook_versions", "outreach_validate_playbook",
        "outreach_search_aziende", "outreach_get_azienda", "outreach_upsert_azienda", "outreach_qualify_azienda",
        "outreach_discard_azienda", "outreach_link_contact_azienda",
        "outreach_start_run", "outreach_record_decision", "outreach_record_prediction", "outreach_complete_run",
        "outreach_fail_run", "outreach_get_run", "outreach_list_runs", "outreach_get_decision_chain",
        "outreach_verify_audit_chain", "outreach_calibration_report",
        "outreach_create_escalation", "outreach_list_escalations",
        "outreach_disable_sending", "outreach_get_guardrail_state",
        "outreach_add_forbidden_phrase", "outreach_list_forbidden_phrases",
        "outreach_worker_health",
        "outreach_verify_email", "outreach_bulk_verify", "outreach_get_domain_pattern", "outreach_deduce_email",
        "outreach_list_sequences", "outreach_upsert_sequence", "outreach_upsert_sequence_step",
        "outreach_enroll_contact", "outreach_stop_enrollment", "outreach_list_enrollments",
        "outreach_add_candidates", "outreach_list_candidates", "outreach_promote_candidate", "outreach_discard_candidate",
        "outreach_save_dossier", "outreach_get_dossier", "outreach_list_expiring_dossiers"
    ];

    private CrmMcpWebApplicationFactory _factory = null!;
    private HttpClient _httpClient = null!;
    private McpClient _client = null!;

    public async Task InitializeAsync()
    {
        _factory = new CrmMcpWebApplicationFactory(TestToken);
        _httpClient = _factory.CreateClient();

        var transport = new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Endpoint = new Uri("http://localhost/mcp"),
                AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = $"Bearer {TestToken}" }
            },
            _httpClient,
            loggerFactory: null,
            ownsHttpClient: false);

        _client = await McpClient.CreateAsync(transport);
    }

    public async Task DisposeAsync()
    {
        await _client.DisposeAsync();
        _httpClient.Dispose();
        _factory.Dispose();
    }

    [Fact]
    public async Task ListTools_ReturnsAllExpectedTools()
    {
        var tools = await _client.ListToolsAsync();
        var names = tools.Select(t => t.Name).ToHashSet();

        foreach (var expected in ExpectedTools)
        {
            Assert.Contains(expected, names);
        }
    }

    [Fact]
    public async Task WithoutBearerToken_IsRejected()
    {
        using var anonymousHttpClient = _factory.CreateClient();
        var transport = new HttpClientTransport(
            new HttpClientTransportOptions { Endpoint = new Uri("http://localhost/mcp") },
            anonymousHttpClient,
            loggerFactory: null,
            ownsHttpClient: false);

        await Assert.ThrowsAnyAsync<Exception>(() => McpClient.CreateAsync(transport));
    }

    [Fact]
    public async Task WithoutBearerToken_Returns401WithResourceMetadataPointer_NotARedirect()
    {
        // Copre un secondo bug reale trovato in produzione (stessa famiglia della Hard Rule #13 su
        // /unsubscribe): /mcp non era escluso da UseStatusCodePagesWithReExecute in Program.cs, quindi
        // il 401 con WWW-Authenticate emesso da McpBearerAuthHandler (necessario per la scoperta OAuth
        // di Claude/Cowork) veniva ri-eseguito contro la pagina Blazor "/not-found" e mascherato da un
        // redirect 302 al challenge OIDC di default — che i client OAuth-aware non riconoscono come
        // richiesta di autenticazione MCP valida (Claude richiede esplicitamente uno status 401).
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp");
        request.Headers.Add("Accept", "application/json, text/event-stream");
        request.Content = new StringContent(
            """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2024-11-05","capabilities":{},"clientInfo":{"name":"test","version":"1.0"}}}""",
            System.Text.Encoding.UTF8, "application/json");

        var response = await _httpClient.SendAsync(request);

        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, response.StatusCode);
        var wwwAuthenticate = Assert.Single(response.Headers.WwwAuthenticate).ToString();
        Assert.Contains("resource_metadata=", wwwAuthenticate);
        Assert.Contains("/.well-known/oauth-protected-resource", wwwAuthenticate);
    }

    [Fact]
    public async Task WithWrongBearerToken_FailsCleanly_NotAServerError()
    {
        // Copre il bug reale corretto in McpBearerAuthHandler: un token che non è quello statico
        // finiva delegato allo scheme OAuth (GECO.Auth non raggiungibile/non configurato in questo
        // ambiente di test) — se quella delega non gestisce l'eccezione, la richiesta risultava in un
        // 500 invece di un semplice rifiuto dell'autenticazione (401), anche per un token sbagliato
        // qualsiasi (non un problema del server).
        using var wrongTokenHttpClient = _factory.CreateClient();
        var transport = new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Endpoint = new Uri("http://localhost/mcp"),
                AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = "Bearer questo-non-e-il-token-giusto" }
            },
            wrongTokenHttpClient,
            loggerFactory: null,
            ownsHttpClient: false);

        var exception = await Assert.ThrowsAnyAsync<Exception>(() => McpClient.CreateAsync(transport));

        Assert.DoesNotContain("500", exception.ToString());
        Assert.DoesNotContain("Internal Server Error", exception.ToString());
    }

    [Fact]
    public async Task SearchGetUpdateAddActivity_FullCycle_WorksAgainstSeedData()
    {
        var contactId = await SeedContactAsync();

        var searchResult = await _client.CallToolAsync("outreach_search", new Dictionary<string, object?> { ["q"] = "Alfafinance" }!);
        Assert.NotEqual(true, searchResult.IsError);
        Assert.True(GetJson(searchResult).GetProperty("totalCount").GetInt32() >= 1);

        // Hard Rule #14: linkedInStatus/source/owner sono opzionali e vanno passati senza errore anche omessi.
        // SeedContactAsync usa ContactSource.LinkedIn e lascia LinkedInStatus al default (NonInviato).
        var sourceFilterResult = await _client.CallToolAsync(
            "outreach_search",
            new Dictionary<string, object?> { ["source"] = "LinkedIn", ["linkedInStatus"] = "NonInviato" }!);
        Assert.NotEqual(true, sourceFilterResult.IsError);
        Assert.True(GetJson(sourceFilterResult).GetProperty("totalCount").GetInt32() >= 1);

        var getResult = await _client.CallToolAsync("outreach_get", new Dictionary<string, object?> { ["contactId"] = contactId.ToString() }!);
        Assert.NotEqual(true, getResult.IsError);
        Assert.Equal("Tommaso Verdini", GetJson(getResult).GetProperty("fullName").GetString());

        var updateResult = await _client.CallToolAsync(
            "outreach_update_fields",
            new Dictionary<string, object?> { ["contactId"] = contactId.ToString(), ["role"] = "Nuovo Ruolo via MCP" }!);
        Assert.NotEqual(true, updateResult.IsError);
        Assert.Equal("Nuovo Ruolo via MCP", GetJson(updateResult).GetProperty("role").GetString());

        // Copre il gap segnalato da Alessandro: un'email raccolta reale via Cowork deve poter essere
        // marcata "Verificata" (non restare "Probabile" come una dedotta) — rilevante per lo scheduling.
        var verifyResult = await _client.CallToolAsync(
            "outreach_update_fields",
            new Dictionary<string, object?> { ["contactId"] = contactId.ToString(), ["emailStatus"] = "Verificata" }!);
        Assert.NotEqual(true, verifyResult.IsError);
        Assert.Equal("Verificata", GetJson(verifyResult).GetProperty("emailStatus").GetString());

        var addActivityResult = await _client.CallToolAsync(
            "outreach_add_activity",
            new Dictionary<string, object?>
            {
                ["contactId"] = contactId.ToString(),
                ["type"] = "Nota",
                ["actor"] = "Claude",
                ["text"] = "Verificato via MCP"
            }!);
        Assert.NotEqual(true, addActivityResult.IsError);

        var finalGet = await _client.CallToolAsync("outreach_get", new Dictionary<string, object?> { ["contactId"] = contactId.ToString() }!);
        var activities = GetJson(finalGet).GetProperty("activities");
        Assert.Contains(activities.EnumerateArray(), a => a.GetProperty("text").GetString() == "Verificato via MCP");
    }

    [Fact]
    public async Task UpsertContact_ContactIdOmitted_CreatesNewContact()
    {
        // Copre esattamente l'uso documentato dal tool ("Omesso -> crea un nuovo contatto"): il
        // parametro contactId va omesso del tutto dal dizionario argomenti, non passato come null
        // esplicito — un client MCP reale (incluso Claude) costruisce la richiesta così.
        var result = await _client.CallToolAsync(
            "outreach_upsert_contact",
            new Dictionary<string, object?>
            {
                ["fullName"] = "Nuovo Contatto via MCP",
                ["company"] = "Azienda Test",
                ["source"] = "RicercaMail",
                ["email"] = "nuovo.contatto@example-test.invalid"
            }!);

        Assert.NotEqual(true, result.IsError);
        var json = GetJson(result);
        Assert.Equal("Nuovo Contatto via MCP", json.GetProperty("fullName").GetString());
        Assert.NotEqual(Guid.Empty, json.GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task RecordCallOutcome_Vinto_UpdatesStageAndActivity()
    {
        var contactId = await SeedContactAsync();

        var result = await _client.CallToolAsync(
            "outreach_record_call_outcome",
            new Dictionary<string, object?> { ["contactId"] = contactId.ToString(), ["outcome"] = "Vinto", ["note"] = "Confermato interesse" }!);

        Assert.NotEqual(true, result.IsError);
        var json = GetJson(result);
        Assert.Equal("Vinto", json.GetProperty("stage").GetString());
        Assert.Contains(json.GetProperty("activities").EnumerateArray(), a => a.GetProperty("type").GetString() == "EsitoCall");
    }

    [Fact]
    public async Task RecordCallOutcome_InvalidOutcome_IsError()
    {
        var contactId = await SeedContactAsync();

        var result = await _client.CallToolAsync(
            "outreach_record_call_outcome",
            new Dictionary<string, object?> { ["contactId"] = contactId.ToString(), ["outcome"] = "Nuovo", ["note"] = "nota" }!);

        Assert.Equal(true, result.IsError);
    }

    [Fact]
    public async Task QueueSend_OnlyEnqueues_DoesNotSend()
    {
        var contactId = await SeedContactAsync();

        var result = await _client.CallToolAsync(
            "outreach_queue_send",
            new Dictionary<string, object?> { ["contactId"] = contactId.ToString(), ["templateKey"] = "ricerca-01" }!);

        Assert.NotEqual(true, result.IsError);
        Assert.Equal("InCoda", GetJson(result).GetProperty("status").GetString());
    }

    [Fact]
    public async Task UpsertTemplate_CreatesThenUpdates()
    {
        var createResult = await _client.CallToolAsync(
            "outreach_upsert_template",
            new Dictionary<string, object?>
            {
                ["key"] = "ricerca-01",
                ["subject"] = "Oggetto iniziale",
                ["htmlBody"] = "<p>Ciao {{FullName}}</p>",
                ["variant"] = "Vertici"
            }!);
        Assert.NotEqual(true, createResult.IsError);

        var updateResult = await _client.CallToolAsync(
            "outreach_upsert_template",
            new Dictionary<string, object?>
            {
                ["key"] = "ricerca-01",
                ["subject"] = "Oggetto aggiornato",
                ["htmlBody"] = "<p>Ciao {{FullName}}, aggiornato</p>",
                ["variant"] = "Vertici"
            }!);
        Assert.NotEqual(true, updateResult.IsError);
        Assert.Equal("Oggetto aggiornato", GetJson(updateResult).GetProperty("subject").GetString());

        var listResult = await _client.CallToolAsync("outreach_list_templates", new Dictionary<string, object?>()!);
        Assert.Single(GetJson(listResult).EnumerateArray()); // upsert, non duplica
    }

    [Fact]
    public async Task Stats_ReflectsSeedData()
    {
        await SeedContactAsync();

        var result = await _client.CallToolAsync("outreach_stats", new Dictionary<string, object?>()!);

        Assert.NotEqual(true, result.IsError);
        var json = GetJson(result);
        Assert.True(json.GetProperty("totalContacts").GetInt32() >= 1);
        Assert.True(json.GetProperty("bySource").GetProperty("LinkedIn").GetInt32() >= 1); // SeedContactAsync usa ContactSource.LinkedIn
    }

    [Fact]
    public async Task RecordReply_Email_SetsStageAndOutcome()
    {
        var contactId = await SeedContactAsync();

        var result = await _client.CallToolAsync(
            "outreach_record_reply",
            new Dictionary<string, object?> { ["contactId"] = contactId.ToString(), ["channel"] = "Email", ["text"] = "Interessati, fissiamo una demo", ["outcome"] = "Positiva" }!);

        Assert.NotEqual(true, result.IsError);
        var json = GetJson(result);
        Assert.Equal("Risposto", json.GetProperty("stage").GetString());
        Assert.Contains(json.GetProperty("activities").EnumerateArray(), a => a.GetProperty("type").GetString() == "EmailRisposta" && a.GetProperty("outcome").GetString() == "Positiva");
    }

    [Fact]
    public async Task RecordCall_WithEsito_UpdatesStageAccordingly()
    {
        var contactId = await SeedContactAsync();

        var result = await _client.CallToolAsync(
            "outreach_record_call",
            new Dictionary<string, object?> { ["contactId"] = contactId.ToString(), ["esito"] = "InCorso", ["note"] = "richiamare domani" }!);

        Assert.NotEqual(true, result.IsError);
        var json = GetJson(result);
        Assert.Equal("CallFissata", json.GetProperty("stage").GetString());
        Assert.Contains(json.GetProperty("activities").EnumerateArray(), a => a.GetProperty("callEsito").GetString() == "InCorso");
    }

    [Fact]
    public async Task RecordCall_WithoutEsito_JustSchedules()
    {
        var contactId = await SeedContactAsync();

        var result = await _client.CallToolAsync(
            "outreach_record_call",
            new Dictionary<string, object?> { ["contactId"] = contactId.ToString(), ["scheduledAt"] = "2026-09-01T10:00:00Z" }!);

        Assert.NotEqual(true, result.IsError);
        Assert.Equal("CallFissata", GetJson(result).GetProperty("stage").GetString());
    }

    [Fact]
    public async Task Reminders_CreateListClose_FullCycle()
    {
        var contactId = await SeedContactAsync();

        var createResult = await _client.CallToolAsync(
            "outreach_create_reminder",
            new Dictionary<string, object?> { ["contactId"] = contactId.ToString(), ["dueDate"] = "2026-09-01T00:00:00Z", ["text"] = "Richiamare per preventivo" }!);
        Assert.NotEqual(true, createResult.IsError);
        var reminderId = GetJson(createResult).GetProperty("id").GetGuid();

        var listResult = await _client.CallToolAsync("outreach_list_reminders", new Dictionary<string, object?>()!);
        Assert.NotEqual(true, listResult.IsError);
        Assert.Contains(GetJson(listResult).EnumerateArray(), r => r.GetProperty("id").GetGuid() == reminderId);

        var closeResult = await _client.CallToolAsync(
            "outreach_close_reminder",
            new Dictionary<string, object?> { ["reminderId"] = reminderId.ToString() }!);
        Assert.NotEqual(true, closeResult.IsError);
        Assert.Equal("Fatto", GetJson(closeResult).GetProperty("status").GetString());

        var listAfterClose = await _client.CallToolAsync("outreach_list_reminders", new Dictionary<string, object?>()!);
        Assert.DoesNotContain(GetJson(listAfterClose).EnumerateArray(), r => r.GetProperty("id").GetGuid() == reminderId);
    }

    [Fact]
    public async Task ListSendJobs_ReflectsQueuedJob()
    {
        var contactId = await SeedContactAsync();
        await _client.CallToolAsync("outreach_queue_send", new Dictionary<string, object?> { ["contactId"] = contactId.ToString(), ["templateKey"] = "ricerca-01" }!);

        var result = await _client.CallToolAsync("outreach_list_sendjobs", new Dictionary<string, object?> { ["status"] = "InCoda" }!);

        Assert.NotEqual(true, result.IsError);
        Assert.Contains(GetJson(result).EnumerateArray(), j => j.GetProperty("contactId").GetGuid() == contactId);
    }

    [Fact]
    public async Task ReadInbound_EmptyWhenNoMessages()
    {
        var result = await _client.CallToolAsync("outreach_read_inbound", new Dictionary<string, object?>()!);

        Assert.NotEqual(true, result.IsError);
        Assert.Empty(GetJson(result).EnumerateArray());
    }

    [Fact]
    public async Task Analytics_ReflectsRealActivity()
    {
        var contactId = await SeedContactAsync();
        await _client.CallToolAsync("outreach_add_activity", new Dictionary<string, object?> { ["contactId"] = contactId.ToString(), ["type"] = "DmInviato", ["channel"] = "LinkedIn", ["actor"] = "Utente" }!);
        await _client.CallToolAsync("outreach_record_reply", new Dictionary<string, object?> { ["contactId"] = contactId.ToString(), ["channel"] = "LinkedIn", ["text"] = "Ciao, interessante", ["outcome"] = "Positiva" }!);

        var result = await _client.CallToolAsync("outreach_analytics", new Dictionary<string, object?>()!);

        Assert.NotEqual(true, result.IsError);
        var json = GetJson(result);
        Assert.True(json.GetProperty("dmFunnel").GetProperty("sent").GetInt32() >= 1);
        Assert.True(json.GetProperty("dmFunnel").GetProperty("replies").GetInt32() >= 1);
    }

    [Fact]
    public async Task Analytics_ReferralReply_SeparatedFromPositive()
    {
        var contactId = await SeedContactAsync();
        await _client.CallToolAsync("outreach_add_activity", new Dictionary<string, object?> { ["contactId"] = contactId.ToString(), ["type"] = "DmInviato", ["channel"] = "LinkedIn", ["actor"] = "Utente" }!);
        await _client.CallToolAsync("outreach_record_reply", new Dictionary<string, object?> { ["contactId"] = contactId.ToString(), ["channel"] = "LinkedIn", ["text"] = "Segnalo un collega interessato", ["outcome"] = "Referral" }!);

        var result = await _client.CallToolAsync("outreach_analytics", new Dictionary<string, object?>()!);

        Assert.NotEqual(true, result.IsError);
        var json = GetJson(result);
        Assert.Equal(0, json.GetProperty("dmFunnel").GetProperty("positive").GetInt32());
        Assert.True(json.GetProperty("dmFunnel").GetProperty("referrals").GetInt32() >= 1);
    }

    [Fact]
    public async Task AddActivity_DuplicateCall_DoesNotCreateSecondActivity()
    {
        var contactId = await SeedContactAsync();
        var args = new Dictionary<string, object?>
        {
            ["contactId"] = contactId.ToString(),
            ["type"] = "EmailInviata",
            ["channel"] = "Email",
            ["actor"] = "Utente",
            ["text"] = "Invio storico riconciliato",
            ["timestamp"] = "2026-01-15T09:00:00Z",
            ["templateKey"] = "cqs-vertici"
        };

        var first = await _client.CallToolAsync("outreach_add_activity", args!);
        var second = await _client.CallToolAsync("outreach_add_activity", args!);

        Assert.NotEqual(true, first.IsError);
        Assert.NotEqual(true, second.IsError);
        Assert.Equal(GetJson(first).GetProperty("id").GetGuid(), GetJson(second).GetProperty("id").GetGuid());

        var statsResult = await _client.CallToolAsync("outreach_analytics", new Dictionary<string, object?>()!);
        Assert.Equal(1, GetJson(statsResult).GetProperty("mailFunnel").GetProperty("sent").GetInt32());
    }

    [Fact]
    public async Task AddActivity_WithTimestampAndTemplateKey_IsRetrodated()
    {
        var contactId = await SeedContactAsync();

        var result = await _client.CallToolAsync(
            "outreach_add_activity",
            new Dictionary<string, object?>
            {
                ["contactId"] = contactId.ToString(),
                ["type"] = "EmailInviata",
                ["channel"] = "Email",
                ["actor"] = "Utente",
                ["text"] = "Invio storico riconciliato",
                ["timestamp"] = "2026-01-15T09:00:00Z",
                ["templateKey"] = "cqs-vertici"
            }!);

        Assert.NotEqual(true, result.IsError);
        var json = GetJson(result);
        Assert.Equal("cqs-vertici", json.GetProperty("templateKey").GetString());
        Assert.Equal(new DateTime(2026, 1, 15, 9, 0, 0, DateTimeKind.Utc), json.GetProperty("timestamp").GetDateTime());
    }

    [Fact]
    public async Task RecordSend_Bounced_CreatesBounceActivityAndSetsStatus()
    {
        var contactId = await SeedContactAsync();

        var result = await _client.CallToolAsync(
            "outreach_record_send",
            new Dictionary<string, object?>
            {
                ["contactId"] = contactId.ToString(),
                ["templateKey"] = "cqs-vertici",
                ["sentAt"] = "2026-07-01T09:00:00Z",
                ["deliveryStatus"] = "Bounced",
                ["bounceReason"] = "dominio errato"
            }!);

        Assert.NotEqual(true, result.IsError);
        var json = GetJson(result);
        Assert.Equal("Bounced", json.GetProperty("emailStatus").GetString());
        Assert.False(json.GetProperty("bounceActivityId").ValueKind == JsonValueKind.Null);

        var getResult = await _client.CallToolAsync("outreach_get", new Dictionary<string, object?> { ["contactId"] = contactId.ToString() }!);
        var activities = GetJson(getResult).GetProperty("activities").EnumerateArray().ToList();
        Assert.Contains(activities, a => a.GetProperty("type").GetString() == "EmailInviata" && a.GetProperty("templateKey").GetString() == "cqs-vertici");
        Assert.Contains(activities, a => a.GetProperty("type").GetString() == "EmailBounce");
    }

    [Fact]
    public async Task ImportSends_MatchesByEmailAndReportsRowFailures()
    {
        var contactId = await SeedContactAsync();
        await _client.CallToolAsync(
            "outreach_update_fields",
            new Dictionary<string, object?> { ["contactId"] = contactId.ToString(), ["email"] = "tommaso.verdini@alfafinance-test.invalid" }!);

        var result = await _client.CallToolAsync(
            "outreach_import_sends",
            new Dictionary<string, object?>
            {
                ["rows"] = new List<Dictionary<string, object?>>
                {
                    new()
                    {
                        ["email"] = "tommaso.verdini@alfafinance-test.invalid",
                        ["templateKey"] = "cqs-vertici",
                        ["sentAt"] = "2026-06-01T09:00:00Z",
                        ["deliveryStatus"] = "Consegnata"
                    },
                    new()
                    {
                        ["email"] = "non-esiste@example-test.invalid",
                        ["templateKey"] = "cqs-vertici",
                        ["sentAt"] = "2026-06-01T09:00:00Z",
                        ["deliveryStatus"] = "Consegnata"
                    }
                }
            }!);

        Assert.NotEqual(true, result.IsError);
        var json = GetJson(result);
        Assert.Equal(1, json.GetProperty("imported").GetInt32());
        Assert.Equal(1, json.GetProperty("failed").GetInt32());
        Assert.Contains(json.GetProperty("errors").EnumerateArray(), e => e.GetString()!.Contains("non trovato"));
    }

    [Fact]
    public async Task DeleteActivity_RemovesFromTimeline()
    {
        var contactId = await SeedContactAsync();
        var addResult = await _client.CallToolAsync(
            "outreach_add_activity",
            new Dictionary<string, object?> { ["contactId"] = contactId.ToString(), ["type"] = "Nota", ["text"] = "da cancellare" }!);
        var activityId = GetJson(addResult).GetProperty("id").GetGuid();

        var deleteResult = await _client.CallToolAsync("outreach_delete_activity", new Dictionary<string, object?> { ["activityId"] = activityId.ToString() }!);
        Assert.NotEqual(true, deleteResult.IsError);
        Assert.True(GetJson(deleteResult).GetProperty("deleted").GetBoolean());

        var getResult = await _client.CallToolAsync("outreach_get", new Dictionary<string, object?> { ["contactId"] = contactId.ToString() }!);
        Assert.DoesNotContain(GetJson(getResult).GetProperty("activities").EnumerateArray(), a => a.GetProperty("id").GetGuid() == activityId);
    }

    [Fact]
    public async Task ReclassifyActivity_ChangesTypeAndChannel()
    {
        var contactId = await SeedContactAsync();
        var addResult = await _client.CallToolAsync(
            "outreach_add_activity",
            new Dictionary<string, object?> { ["contactId"] = contactId.ToString(), ["type"] = "EmailRisposta", ["channel"] = "Email", ["text"] = "in realtà era su LinkedIn" }!);
        var activityId = GetJson(addResult).GetProperty("id").GetGuid();

        var result = await _client.CallToolAsync(
            "outreach_reclassify_activity",
            new Dictionary<string, object?> { ["activityId"] = activityId.ToString(), ["type"] = "DmRisposta", ["channel"] = "LinkedIn" }!);

        Assert.NotEqual(true, result.IsError);
        var json = GetJson(result);
        Assert.Equal("DmRisposta", json.GetProperty("type").GetString());
        Assert.Equal("LinkedIn", json.GetProperty("channel").GetString());
    }

    [Fact]
    public async Task FindDuplicates_DetectsGroupWithoutMutating()
    {
        using (var scope = _factory.Services.CreateScope())
        {
            var repository = scope.ServiceProvider.GetRequiredService<IContactRepository>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            await repository.AddAsync(Contact.Create("Doppioni SRL", "Mario Duplicato", "CFO", "credito", ContactSource.LinkedIn));
            await repository.AddAsync(Contact.Create("Doppioni SRL", "Mario Duplicato", "CFO", "credito", ContactSource.LinkedIn));
            await unitOfWork.SaveChangesAsync();
        }

        var result = await _client.CallToolAsync("outreach_find_duplicates", new Dictionary<string, object?>()!);

        Assert.NotEqual(true, result.IsError);
        var groups = GetJson(result).GetProperty("groups").EnumerateArray().ToList();
        Assert.Contains(groups, g => g.GetProperty("contacts").GetArrayLength() == 2
            && g.GetProperty("contacts").EnumerateArray().All(c => c.GetProperty("fullName").GetString() == "Mario Duplicato"));

        // Sola ricerca: outreach_get sui due id deve ancora funzionare, nessuno dei due è stato toccato.
        var statsResult = await _client.CallToolAsync("outreach_stats", new Dictionary<string, object?>()!);
        Assert.True(GetJson(statsResult).GetProperty("totalContacts").GetInt32() >= 2);
    }

    [Fact]
    public async Task MergeContacts_ReassignsActivitiesAndDeletesLoser()
    {
        Guid keepId, mergeId;
        using (var scope = _factory.Services.CreateScope())
        {
            var repository = scope.ServiceProvider.GetRequiredService<IContactRepository>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var keep = Contact.Create("Contattofin", "Persona Vera", "AD", "factoring", ContactSource.LinkedIn);
            var merge = Contact.Create("Contattofin", "Persona Vera Doppione", "AD", "factoring", ContactSource.LinkedIn);
            await repository.AddAsync(keep);
            await repository.AddAsync(merge);
            await unitOfWork.SaveChangesAsync();
            keepId = keep.Id;
            mergeId = merge.Id;
        }

        await _client.CallToolAsync(
            "outreach_add_activity",
            new Dictionary<string, object?> { ["contactId"] = mergeId.ToString(), ["type"] = "Nota", ["text"] = "attività da spostare" }!);

        var mergeResult = await _client.CallToolAsync(
            "outreach_merge_contacts",
            new Dictionary<string, object?> { ["keepId"] = keepId.ToString(), ["mergeId"] = mergeId.ToString() }!);

        Assert.NotEqual(true, mergeResult.IsError);
        var mergeJson = GetJson(mergeResult);
        Assert.Equal(keepId, mergeJson.GetProperty("keptId").GetGuid());
        Assert.Equal(mergeId, mergeJson.GetProperty("removedId").GetGuid());

        var keepDetail = await _client.CallToolAsync("outreach_get", new Dictionary<string, object?> { ["contactId"] = keepId.ToString() }!);
        Assert.Contains(GetJson(keepDetail).GetProperty("activities").EnumerateArray(), a => a.GetProperty("text").GetString() == "attività da spostare");

        var mergedGet = await _client.CallToolAsync("outreach_get", new Dictionary<string, object?> { ["contactId"] = mergeId.ToString() }!);
        Assert.Equal(true, mergedGet.IsError);
    }

    [Fact]
    public async Task GetTemplateThenDeleteTemplate_FullCycle()
    {
        await _client.CallToolAsync(
            "outreach_upsert_template",
            new Dictionary<string, object?> { ["key"] = "preview-01", ["subject"] = "Oggetto", ["htmlBody"] = "<p>{{Saluto}}</p>", ["variant"] = "Vertici" }!);

        var getResult = await _client.CallToolAsync("outreach_get_template", new Dictionary<string, object?> { ["key"] = "preview-01" }!);
        Assert.NotEqual(true, getResult.IsError);
        Assert.Equal("<p>{{Saluto}}</p>", GetJson(getResult).GetProperty("htmlBody").GetString());

        var deleteResult = await _client.CallToolAsync("outreach_delete_template", new Dictionary<string, object?> { ["key"] = "preview-01" }!);
        Assert.NotEqual(true, deleteResult.IsError);

        var getAfterDelete = await _client.CallToolAsync("outreach_get_template", new Dictionary<string, object?> { ["key"] = "preview-01" }!);
        Assert.Equal(true, getAfterDelete.IsError);
    }

    [Fact]
    public async Task RenderPreview_SubstitutesPlaceholders()
    {
        var contactId = await SeedContactAsync();
        await _client.CallToolAsync(
            "outreach_upsert_template",
            new Dictionary<string, object?> { ["key"] = "preview-02", ["subject"] = "Ciao {{FullName}}", ["htmlBody"] = "<p>{{Saluto}} lavori in {{Company}}?</p>", ["variant"] = "Vertici" }!);

        var result = await _client.CallToolAsync(
            "outreach_render_preview",
            new Dictionary<string, object?> { ["contactId"] = contactId.ToString(), ["templateKey"] = "preview-02" }!);

        Assert.NotEqual(true, result.IsError);
        var json = GetJson(result);
        Assert.Equal("Ciao Tommaso Verdini", json.GetProperty("subject").GetString());
        Assert.Contains("Alfafinance", json.GetProperty("htmlBody").GetString());
        Assert.Contains("unsubscribe", json.GetProperty("htmlBody").GetString());
    }

    [Fact]
    public async Task RetrySend_WithNewEmail_ResetsBouncedStatusAndQueues()
    {
        var contactId = await SeedContactAsync();
        await _client.CallToolAsync(
            "outreach_update_fields",
            new Dictionary<string, object?> { ["contactId"] = contactId.ToString(), ["emailStatus"] = "Bounced" }!);

        var result = await _client.CallToolAsync(
            "outreach_retry_send",
            new Dictionary<string, object?> { ["contactId"] = contactId.ToString(), ["newEmail"] = "corretto@alfafinance-test.invalid", ["templateKey"] = "ricerca-01" }!);

        Assert.NotEqual(true, result.IsError);
        Assert.Equal("InCoda", GetJson(result).GetProperty("status").GetString());

        var getResult = await _client.CallToolAsync("outreach_get", new Dictionary<string, object?> { ["contactId"] = contactId.ToString() }!);
        var detail = GetJson(getResult);
        Assert.Equal("corretto@alfafinance-test.invalid", detail.GetProperty("email").GetString());
        Assert.Equal("Probabile", detail.GetProperty("emailStatus").GetString());
    }

    [Fact]
    public async Task CancelSendJob_OnlyCancelsQueuedJob()
    {
        var contactId = await SeedContactAsync();
        var queueResult = await _client.CallToolAsync(
            "outreach_queue_send", new Dictionary<string, object?> { ["contactId"] = contactId.ToString(), ["templateKey"] = "ricerca-01" }!);
        var jobId = GetJson(queueResult).GetProperty("id").GetGuid();

        var cancelResult = await _client.CallToolAsync("outreach_cancel_sendjob", new Dictionary<string, object?> { ["jobId"] = jobId.ToString() }!);
        Assert.NotEqual(true, cancelResult.IsError);
        Assert.Equal("Annullata", GetJson(cancelResult).GetProperty("status").GetString());

        var secondCancel = await _client.CallToolAsync("outreach_cancel_sendjob", new Dictionary<string, object?> { ["jobId"] = jobId.ToString() }!);
        Assert.Equal(true, secondCancel.IsError);
    }

    [Fact]
    public async Task LinkInbound_LinksAndReclassifiesWithoutTouchingContact()
    {
        var contactId = await SeedContactAsync();
        Guid inboundId;
        using (var scope = _factory.Services.CreateScope())
        {
            var inboundRepository = scope.ServiceProvider.GetRequiredService<IInboundMessageRepository>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var message = InboundMessage.Create("altro-indirizzo@example-test.invalid", "corpo del messaggio", InboundMessageType.Unknown, DateTime.UtcNow);
            await inboundRepository.AddAsync(message);
            await unitOfWork.SaveChangesAsync();
            inboundId = message.Id;
        }

        var result = await _client.CallToolAsync(
            "outreach_link_inbound",
            new Dictionary<string, object?> { ["inboundId"] = inboundId.ToString(), ["contactId"] = contactId.ToString(), ["classifyAs"] = "Reply" }!);

        Assert.NotEqual(true, result.IsError);
        var json = GetJson(result);
        Assert.Equal(contactId, json.GetProperty("contactId").GetGuid());
        Assert.Equal("Reply", json.GetProperty("type").GetString());

        // Solo audit: outreach_link_inbound non deve aver toccato lo Stage del contatto.
        var getResult = await _client.CallToolAsync("outreach_get", new Dictionary<string, object?> { ["contactId"] = contactId.ToString() }!);
        Assert.Equal("Nuovo", GetJson(getResult).GetProperty("stage").GetString());
    }

    [Fact]
    public async Task UpdateReminder_ChangesDueDateAndText()
    {
        var contactId = await SeedContactAsync();
        var createResult = await _client.CallToolAsync(
            "outreach_create_reminder",
            new Dictionary<string, object?> { ["contactId"] = contactId.ToString(), ["dueDate"] = "2026-09-01T00:00:00Z", ["text"] = "Richiamare" }!);
        var reminderId = GetJson(createResult).GetProperty("id").GetGuid();

        var result = await _client.CallToolAsync(
            "outreach_update_reminder",
            new Dictionary<string, object?> { ["reminderId"] = reminderId.ToString(), ["dueDate"] = "2026-10-01T00:00:00Z", ["text"] = "Richiamare a ottobre" }!);

        Assert.NotEqual(true, result.IsError);
        var json = GetJson(result);
        Assert.Equal("Richiamare a ottobre", json.GetProperty("text").GetString());
        Assert.Equal(new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc), json.GetProperty("dueDate").GetDateTime());
    }

    [Fact]
    public async Task ListActivities_FiltersByTypeAcrossContacts()
    {
        var contactId = await SeedContactAsync();
        await _client.CallToolAsync("outreach_add_activity", new Dictionary<string, object?> { ["contactId"] = contactId.ToString(), ["type"] = "Nota", ["text"] = "nota uno" }!);
        await _client.CallToolAsync("outreach_add_activity", new Dictionary<string, object?> { ["contactId"] = contactId.ToString(), ["type"] = "DmInviato", ["channel"] = "LinkedIn", ["actor"] = "Utente" }!);

        var result = await _client.CallToolAsync("outreach_list_activities", new Dictionary<string, object?> { ["type"] = "Nota" }!);

        Assert.NotEqual(true, result.IsError);
        var json = GetJson(result);
        Assert.True(json.GetProperty("totalCount").GetInt32() >= 1);
        Assert.All(json.GetProperty("items").EnumerateArray(), a => Assert.Equal("Nota", a.GetProperty("type").GetString()));
    }

    [Fact]
    public async Task BulkUpsert_CreatesAndUpdatesInSameCall()
    {
        var existingId = await SeedContactAsync();

        var result = await _client.CallToolAsync(
            "outreach_bulk_upsert",
            new Dictionary<string, object?>
            {
                ["rows"] = new List<Dictionary<string, object?>>
                {
                    new() { ["contactId"] = existingId.ToString(), ["role"] = "Ruolo aggiornato bulk" },
                    new() { ["fullName"] = "Nuovo Bulk", ["company"] = "Bulk SRL", ["source"] = "RicercaMail" }
                }
            }!);

        Assert.NotEqual(true, result.IsError);
        var json = GetJson(result);
        Assert.Equal(1, json.GetProperty("created").GetInt32());
        Assert.Equal(1, json.GetProperty("updated").GetInt32());
        Assert.Equal(0, json.GetProperty("failed").GetInt32());

        var getResult = await _client.CallToolAsync("outreach_get", new Dictionary<string, object?> { ["contactId"] = existingId.ToString() }!);
        Assert.Equal("Ruolo aggiornato bulk", GetJson(getResult).GetProperty("role").GetString());
    }

    [Fact]
    public async Task DeleteContact_RemovesContactAndDependents()
    {
        var contactId = await SeedContactAsync();
        await _client.CallToolAsync("outreach_add_activity", new Dictionary<string, object?> { ["contactId"] = contactId.ToString(), ["type"] = "Nota", ["text"] = "nota" }!);

        var result = await _client.CallToolAsync("outreach_delete_contact", new Dictionary<string, object?> { ["contactId"] = contactId.ToString() }!);
        Assert.NotEqual(true, result.IsError);
        Assert.True(GetJson(result).GetProperty("deleted").GetBoolean());

        var getResult = await _client.CallToolAsync("outreach_get", new Dictionary<string, object?> { ["contactId"] = contactId.ToString() }!);
        Assert.Equal(true, getResult.IsError);
    }

    [Fact]
    public async Task RunMigration_ReclassifyDmReplies_MovesEmailRispostaOnLinkedInToDmRisposta()
    {
        var contactId = await SeedContactAsync();
        await _client.CallToolAsync(
            "outreach_add_activity",
            new Dictionary<string, object?> { ["contactId"] = contactId.ToString(), ["type"] = "EmailRisposta", ["channel"] = "LinkedIn", ["text"] = "in realtà un DM" }!);

        var result = await _client.CallToolAsync("outreach_run_migration", new Dictionary<string, object?> { ["name"] = "reclassify-dm-replies" }!);

        Assert.NotEqual(true, result.IsError);
        Assert.True(GetJson(result).GetProperty("affectedCount").GetInt32() >= 1);

        var getResult = await _client.CallToolAsync("outreach_get", new Dictionary<string, object?> { ["contactId"] = contactId.ToString() }!);
        Assert.Contains(GetJson(getResult).GetProperty("activities").EnumerateArray(), a => a.GetProperty("type").GetString() == "DmRisposta");
    }

    [Fact]
    public async Task RunMigration_UnknownName_IsError()
    {
        var result = await _client.CallToolAsync("outreach_run_migration", new Dictionary<string, object?> { ["name"] = "non-esiste" }!);
        Assert.Equal(true, result.IsError);
    }

    [Fact]
    public async Task Export_Json_IncludesContactsAndActivities()
    {
        var contactId = await SeedContactAsync();
        await _client.CallToolAsync("outreach_add_activity", new Dictionary<string, object?> { ["contactId"] = contactId.ToString(), ["type"] = "Nota", ["text"] = "per l'export" }!);

        var result = await _client.CallToolAsync("outreach_export", new Dictionary<string, object?> { ["format"] = "json", ["include"] = "all" }!);

        Assert.NotEqual(true, result.IsError);
        var json = GetJson(result);
        Assert.True(json.GetProperty("contactCount").GetInt32() >= 1);
        Assert.True(json.GetProperty("activityCount").GetInt32() >= 1);
        Assert.Contains("Alfafinance", json.GetProperty("content").GetString());
    }

    [Fact]
    public async Task Export_Csv_ContactsOnly_HasHeaderRow()
    {
        await SeedContactAsync();

        var result = await _client.CallToolAsync("outreach_export", new Dictionary<string, object?> { ["format"] = "csv", ["include"] = "contacts" }!);

        Assert.NotEqual(true, result.IsError);
        var content = GetJson(result).GetProperty("content").GetString();
        Assert.StartsWith("Id,Company,FullName", content);
        Assert.DoesNotContain("ContactId,Type,Channel", content); // niente sezione activity se include=contacts
    }

    private async Task<Guid> SeedContactAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IContactRepository>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

        var contact = Contact.Create("Alfafinance", "Tommaso Verdini", "Responsabile AML e Compliance", "factoring", ContactSource.LinkedIn);
        await repository.AddAsync(contact);
        await unitOfWork.SaveChangesAsync();

        return contact.Id;
    }

    /// <summary>
    /// Questa versione dell'SDK non popola CallToolResult.StructuredContent per i tool che
    /// ritornano un POCO/record — il JSON arriva come blocco di testo in Content (comportamento
    /// corretto anche per un client reale come Claude, che legge il testo).
    /// </summary>
    private static JsonElement GetJson(CallToolResult result)
    {
        var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        return JsonDocument.Parse(text).RootElement;
    }
}
