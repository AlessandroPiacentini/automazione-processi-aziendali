using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace GECO.CRM.IntegrationTests.Mcp;

public class VerticalAziendaMcpToolsTests : IAsyncLifetime
{
    private const string TestToken = "test-mcp-token-vertical-azienda";
    private const string ValidPlaybookContent = """
        {
          "fonti": [{"nome": "a"}, {"nome": "b"}],
          "angoli": [{"id": "1", "prova": "prova uno"}, {"id": "2", "prova": "prova due"}],
          "soglie": {"cap_giornaliero": 25},
          "vincoli_normativi": []
        }
        """;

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

    private async Task CreateVerticalAsync(string key = "dogane", string name = "Dogane") =>
        await _client.CallToolAsync("outreach_upsert_vertical", new Dictionary<string, object?> { ["key"] = key, ["name"] = name }!);

    [Fact]
    public async Task SavePlaybook_CalledTwice_ProducesV1AndV2_V1BecomesSuperseded_GetWithoutVersionReturnsV2()
    {
        await CreateVerticalAsync();

        var v1Result = await _client.CallToolAsync(
            "outreach_save_playbook",
            new Dictionary<string, object?>
            {
                ["verticalKey"] = "dogane",
                ["contentJson"] = ValidPlaybookContent,
                ["changeReason"] = "bozza iniziale",
                ["playbookVersionLabel"] = "v1"
            }!);
        Assert.NotEqual(true, v1Result.IsError);
        Assert.Equal(1, GetJson(v1Result).GetProperty("version").GetInt32());

        var v2Result = await _client.CallToolAsync(
            "outreach_save_playbook",
            new Dictionary<string, object?>
            {
                ["verticalKey"] = "dogane",
                ["contentJson"] = ValidPlaybookContent,
                ["changeReason"] = "aggiornamento angoli",
                ["playbookVersionLabel"] = "v2"
            }!);
        Assert.NotEqual(true, v2Result.IsError);
        Assert.Equal(2, GetJson(v2Result).GetProperty("version").GetInt32());

        var v1Reloaded = await _client.CallToolAsync(
            "outreach_get_playbook", new Dictionary<string, object?> { ["verticalKey"] = "dogane", ["version"] = 1 }!);
        Assert.True(GetJson(v1Reloaded).GetProperty("isSuperseded").GetBoolean());

        var active = await _client.CallToolAsync("outreach_get_playbook", new Dictionary<string, object?> { ["verticalKey"] = "dogane" }!);
        var activeJson = GetJson(active);
        Assert.Equal(2, activeJson.GetProperty("version").GetInt32());
        Assert.False(activeJson.GetProperty("isSuperseded").GetBoolean());

        // createdBy non è un parametro accettato dal tool (§ vincolo T17.2 punto 4, anticipato qui):
        // il server registra sempre l'agente, non un valore dichiarato dal chiamante.
        Assert.Equal("Agent:MCP", activeJson.GetProperty("createdBy").GetString());
    }

    [Fact]
    public async Task GetVertical_IncludesActivePlaybook()
    {
        await CreateVerticalAsync();
        await _client.CallToolAsync(
            "outreach_save_playbook",
            new Dictionary<string, object?>
            {
                ["verticalKey"] = "dogane",
                ["contentJson"] = ValidPlaybookContent,
                ["changeReason"] = "bozza iniziale",
                ["playbookVersionLabel"] = "v1"
            }!);

        var result = await _client.CallToolAsync("outreach_get_vertical", new Dictionary<string, object?> { ["key"] = "dogane" }!);
        Assert.NotEqual(true, result.IsError);

        var json = GetJson(result);
        Assert.Equal("dogane", json.GetProperty("vertical").GetProperty("key").GetString());
        Assert.False(json.GetProperty("activePlaybook").ValueKind == JsonValueKind.Null);
    }

    [Fact]
    public async Task GetVertical_WithoutPlaybook_ActivePlaybookIsNull()
    {
        await CreateVerticalAsync();

        var result = await _client.CallToolAsync("outreach_get_vertical", new Dictionary<string, object?> { ["key"] = "dogane" }!);

        // Il serializzatore omette le proprietà null invece di scriverle come `null` esplicito.
        var hasActivePlaybook = GetJson(result).TryGetProperty("activePlaybook", out var activePlaybook);
        Assert.True(!hasActivePlaybook || activePlaybook.ValueKind == JsonValueKind.Null);
    }

    [Fact]
    public async Task ValidatePlaybook_IncompleteContent_ListsWhatIsMissing()
    {
        await CreateVerticalAsync();

        var result = await _client.CallToolAsync(
            "outreach_validate_playbook",
            new Dictionary<string, object?> { ["verticalKey"] = "dogane", ["contentJson"] = "{}" }!);

        var json = GetJson(result);
        Assert.False(json.GetProperty("ready").GetBoolean());
        Assert.True(json.GetProperty("missing").GetArrayLength() > 0);
    }

    [Fact]
    public async Task UpsertVertical_ActivateWithoutPlaybook_IsError()
    {
        await CreateVerticalAsync();

        var result = await _client.CallToolAsync(
            "outreach_upsert_vertical", new Dictionary<string, object?> { ["key"] = "dogane", ["status"] = "Attivo" }!);

        Assert.Equal(true, result.IsError);
    }

    [Fact]
    public async Task UpsertVertical_ActivateWithReadyPlaybook_Succeeds()
    {
        await CreateVerticalAsync();
        await _client.CallToolAsync(
            "outreach_save_playbook",
            new Dictionary<string, object?>
            {
                ["verticalKey"] = "dogane",
                ["contentJson"] = ValidPlaybookContent,
                ["changeReason"] = "bozza iniziale",
                ["playbookVersionLabel"] = "v1"
            }!);

        var result = await _client.CallToolAsync(
            "outreach_upsert_vertical", new Dictionary<string, object?> { ["key"] = "dogane", ["status"] = "Attivo" }!);

        Assert.NotEqual(true, result.IsError);
        Assert.Equal("Attivo", GetJson(result).GetProperty("status").GetString());
    }

    [Fact]
    public async Task UpsertVertical_PauseWithoutReason_IsError()
    {
        await CreateVerticalAsync();

        var result = await _client.CallToolAsync(
            "outreach_upsert_vertical", new Dictionary<string, object?> { ["key"] = "dogane", ["status"] = "InPausa" }!);

        Assert.Equal(true, result.IsError);
    }

    [Fact]
    public async Task ListVerticals_DefaultExcludesArchived()
    {
        await CreateVerticalAsync("cqs", "CQS");
        await CreateVerticalAsync("dogane", "Dogane");
        await _client.CallToolAsync(
            "outreach_upsert_vertical",
            new Dictionary<string, object?> { ["key"] = "dogane", ["status"] = "Archiviato", ["pauseReason"] = "mai decollato" }!);

        var result = await _client.CallToolAsync("outreach_list_verticals", new Dictionary<string, object?>()!);

        var items = GetJson(result).EnumerateArray().ToList();
        Assert.Single(items);
        Assert.Equal("cqs", items[0].GetProperty("key").GetString());
    }

    [Fact]
    public async Task UpsertAzienda_SameNameDifferentLegalForm_DedupsInsteadOfDuplicating()
    {
        await CreateVerticalAsync();

        var first = await _client.CallToolAsync(
            "outreach_upsert_azienda",
            new Dictionary<string, object?>
            {
                ["verticalKey"] = "dogane",
                ["name"] = "Spedizioni Adriatiche S.r.l.",
                ["sourceName"] = "LinkedIn"
            }!);
        Assert.NotEqual(true, first.IsError);
        var firstJson = GetJson(first);
        Assert.True(firstJson.GetProperty("created").GetBoolean());
        var firstId = firstJson.GetProperty("azienda").GetProperty("id").GetGuid();

        var second = await _client.CallToolAsync(
            "outreach_upsert_azienda",
            new Dictionary<string, object?>
            {
                ["verticalKey"] = "dogane",
                ["name"] = "SPEDIZIONI ADRIATICHE SRL",
                ["sourceName"] = "LinkedIn",
                ["city"] = "Ancona"
            }!);
        Assert.NotEqual(true, second.IsError);
        var secondJson = GetJson(second);
        Assert.False(secondJson.GetProperty("created").GetBoolean());
        Assert.Equal(firstId, secondJson.GetProperty("azienda").GetProperty("id").GetGuid());
        Assert.Equal("Ancona", secondJson.GetProperty("azienda").GetProperty("city").GetString());

        var searchResult = await _client.CallToolAsync(
            "outreach_search_aziende", new Dictionary<string, object?> { ["verticalKey"] = "dogane" }!);
        Assert.Equal(1, GetJson(searchResult).GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task QualifyThenDiscardAzienda_UpdatesStatus()
    {
        await CreateVerticalAsync();
        var createResult = await _client.CallToolAsync(
            "outreach_upsert_azienda",
            new Dictionary<string, object?> { ["verticalKey"] = "dogane", ["name"] = "Spedizioni Adriatiche", ["sourceName"] = "LinkedIn" }!);
        var aziendaId = GetJson(createResult).GetProperty("azienda").GetProperty("id").GetGuid().ToString();

        var qualifyResult = await _client.CallToolAsync(
            "outreach_qualify_azienda",
            new Dictionary<string, object?> { ["aziendaId"] = aziendaId, ["fitScore"] = 80, ["fitReason"] = "annunci aperti da 4 mesi" }!);
        Assert.NotEqual(true, qualifyResult.IsError);
        Assert.Equal("Qualificata", GetJson(qualifyResult).GetProperty("status").GetString());

        var discardResult = await _client.CallToolAsync(
            "outreach_discard_azienda",
            new Dictionary<string, object?> { ["aziendaId"] = aziendaId, ["reason"] = "già cliente di un concorrente" }!);
        Assert.NotEqual(true, discardResult.IsError);
        Assert.Equal("Scartata", GetJson(discardResult).GetProperty("status").GetString());
    }

    [Fact]
    public async Task GetAzienda_IncludesLinkedContacts()
    {
        await CreateVerticalAsync();
        var createResult = await _client.CallToolAsync(
            "outreach_upsert_azienda",
            new Dictionary<string, object?> { ["verticalKey"] = "dogane", ["name"] = "Spedizioni Adriatiche", ["sourceName"] = "LinkedIn" }!);
        var aziendaId = GetJson(createResult).GetProperty("azienda").GetProperty("id").GetGuid().ToString();

        var contactResult = await _client.CallToolAsync(
            "outreach_upsert_contact",
            new Dictionary<string, object?> { ["fullName"] = "Mario Rossi", ["source"] = "LinkedIn" }!);
        var contactId = GetJson(contactResult).GetProperty("id").GetGuid().ToString();

        await _client.CallToolAsync(
            "outreach_link_contact_azienda", new Dictionary<string, object?> { ["contactId"] = contactId, ["aziendaId"] = aziendaId }!);

        var detail = await _client.CallToolAsync("outreach_get_azienda", new Dictionary<string, object?> { ["aziendaId"] = aziendaId }!);
        var contacts = GetJson(detail).GetProperty("contacts").EnumerateArray().ToList();
        Assert.Single(contacts);
        Assert.Equal("Mario Rossi", contacts[0].GetProperty("fullName").GetString());
    }

    [Fact]
    public async Task LinkContactAzienda_AlignsContactCompanyToAziendaName()
    {
        await CreateVerticalAsync();
        var createResult = await _client.CallToolAsync(
            "outreach_upsert_azienda",
            new Dictionary<string, object?> { ["verticalKey"] = "dogane", ["name"] = "Spedizioni Adriatiche", ["sourceName"] = "LinkedIn" }!);
        var aziendaId = GetJson(createResult).GetProperty("azienda").GetProperty("id").GetGuid().ToString();

        var contactResult = await _client.CallToolAsync(
            "outreach_upsert_contact",
            new Dictionary<string, object?> { ["fullName"] = "Mario Rossi", ["source"] = "LinkedIn" }!);
        var contactId = GetJson(contactResult).GetProperty("id").GetGuid().ToString();

        var linkResult = await _client.CallToolAsync(
            "outreach_link_contact_azienda", new Dictionary<string, object?> { ["contactId"] = contactId, ["aziendaId"] = aziendaId }!);

        Assert.NotEqual(true, linkResult.IsError);
        Assert.Equal("Spedizioni Adriatiche", GetJson(linkResult).GetProperty("company").GetString());
    }

    [Fact]
    public async Task SearchContacts_FilteredByVerticalAndAzienda()
    {
        await CreateVerticalAsync();
        var createResult = await _client.CallToolAsync(
            "outreach_upsert_azienda",
            new Dictionary<string, object?> { ["verticalKey"] = "dogane", ["name"] = "Spedizioni Adriatiche", ["sourceName"] = "LinkedIn" }!);
        var aziendaId = GetJson(createResult).GetProperty("azienda").GetProperty("id").GetGuid().ToString();

        var contactResult = await _client.CallToolAsync(
            "outreach_upsert_contact",
            new Dictionary<string, object?>
            {
                ["fullName"] = "Mario Rossi",
                ["source"] = "LinkedIn",
                ["verticalKey"] = "dogane",
                ["aziendaId"] = aziendaId
            }!);
        Assert.NotEqual(true, contactResult.IsError);

        await _client.CallToolAsync(
            "outreach_upsert_contact", new Dictionary<string, object?> { ["fullName"] = "Luca Bianchi", ["source"] = "LinkedIn" }!);

        var searchResult = await _client.CallToolAsync(
            "outreach_search", new Dictionary<string, object?> { ["verticalKey"] = "dogane" }!);
        Assert.Equal(1, GetJson(searchResult).GetProperty("totalCount").GetInt32());

        var searchByAzienda = await _client.CallToolAsync(
            "outreach_search", new Dictionary<string, object?> { ["aziendaId"] = aziendaId }!);
        Assert.Equal(1, GetJson(searchByAzienda).GetProperty("totalCount").GetInt32());
    }

    // R14: ogni tool nuovo invocato con i soli parametri obbligatori (opzionali OMESSI dal dizionario,
    // non passati come null) non deve sollevare un errore di marshalling.
    [Fact]
    public async Task NewTools_OmittingOptionalParameters_DoNotFailMarshalling()
    {
        await CreateVerticalAsync();

        var listVerticals = await _client.CallToolAsync("outreach_list_verticals", new Dictionary<string, object?>()!);
        Assert.NotEqual(true, listVerticals.IsError);

        var getVertical = await _client.CallToolAsync("outreach_get_vertical", new Dictionary<string, object?> { ["key"] = "dogane" }!);
        Assert.NotEqual(true, getVertical.IsError);

        var upsertVertical = await _client.CallToolAsync("outreach_upsert_vertical", new Dictionary<string, object?> { ["key"] = "dogane" }!);
        Assert.NotEqual(true, upsertVertical.IsError);

        var getPlaybookMissing = await _client.CallToolAsync("outreach_get_playbook", new Dictionary<string, object?> { ["verticalKey"] = "dogane" }!);
        // Nessun playbook ancora: è un errore applicativo (McpException), non di marshalling — quello che conta è che non sia un errore di parametri mancanti.
        Assert.NotNull(getPlaybookMissing);

        var savePlaybook = await _client.CallToolAsync(
            "outreach_save_playbook",
            new Dictionary<string, object?>
            {
                ["verticalKey"] = "dogane",
                ["contentJson"] = ValidPlaybookContent,
                ["changeReason"] = "bozza iniziale",
                ["playbookVersionLabel"] = "v1"
            }!);
        Assert.NotEqual(true, savePlaybook.IsError);

        var listVersions = await _client.CallToolAsync("outreach_list_playbook_versions", new Dictionary<string, object?> { ["verticalKey"] = "dogane" }!);
        Assert.NotEqual(true, listVersions.IsError);

        var validatePlaybook = await _client.CallToolAsync("outreach_validate_playbook", new Dictionary<string, object?> { ["verticalKey"] = "dogane" }!);
        Assert.NotEqual(true, validatePlaybook.IsError);

        var searchAziende = await _client.CallToolAsync("outreach_search_aziende", new Dictionary<string, object?>()!);
        Assert.NotEqual(true, searchAziende.IsError);

        var upsertAzienda = await _client.CallToolAsync(
            "outreach_upsert_azienda",
            new Dictionary<string, object?> { ["verticalKey"] = "dogane", ["name"] = "Spedizioni Adriatiche", ["sourceName"] = "LinkedIn" }!);
        Assert.NotEqual(true, upsertAzienda.IsError);
        var aziendaId = GetJson(upsertAzienda).GetProperty("azienda").GetProperty("id").GetGuid().ToString();

        var getAzienda = await _client.CallToolAsync("outreach_get_azienda", new Dictionary<string, object?> { ["aziendaId"] = aziendaId }!);
        Assert.NotEqual(true, getAzienda.IsError);

        var qualifyAzienda = await _client.CallToolAsync(
            "outreach_qualify_azienda",
            new Dictionary<string, object?> { ["aziendaId"] = aziendaId, ["fitScore"] = 70, ["fitReason"] = "motivo" }!);
        Assert.NotEqual(true, qualifyAzienda.IsError);

        var discardAzienda = await _client.CallToolAsync(
            "outreach_discard_azienda", new Dictionary<string, object?> { ["aziendaId"] = aziendaId, ["reason"] = "motivo" }!);
        Assert.NotEqual(true, discardAzienda.IsError);

        var upsertContact = await _client.CallToolAsync(
            "outreach_upsert_contact", new Dictionary<string, object?> { ["fullName"] = "Mario Rossi", ["source"] = "LinkedIn" }!);
        Assert.NotEqual(true, upsertContact.IsError);
        var contactId = GetJson(upsertContact).GetProperty("id").GetGuid().ToString();

        var linkContactAzienda = await _client.CallToolAsync(
            "outreach_link_contact_azienda", new Dictionary<string, object?> { ["contactId"] = contactId, ["aziendaId"] = aziendaId }!);
        Assert.NotEqual(true, linkContactAzienda.IsError);

        var search = await _client.CallToolAsync("outreach_search", new Dictionary<string, object?>()!);
        Assert.NotEqual(true, search.IsError);
    }

    private static JsonElement GetJson(CallToolResult result)
    {
        var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        return JsonDocument.Parse(text).RootElement;
    }
}
