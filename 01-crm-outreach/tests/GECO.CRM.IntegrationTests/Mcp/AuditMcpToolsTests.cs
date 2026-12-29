using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace GECO.CRM.IntegrationTests.Mcp;

public class AuditMcpToolsTests : IAsyncLifetime
{
    private const string TestToken = "test-mcp-token-audit";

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

    private async Task<string> StartRunAsync(string runType = "Sourcing", string role = "Sourcer")
    {
        var result = await _client.CallToolAsync(
            "outreach_start_run", new Dictionary<string, object?> { ["runType"] = runType, ["role"] = role }!);
        Assert.NotEqual(true, result.IsError);
        return GetJson(result).GetProperty("id").GetString()!;
    }

    [Fact]
    public async Task FullCycle_StartRun_ThreeDecisions_Prediction_CompleteRun_GetRun_ReturnsEverythingInOrderWithIntactChain()
    {
        var runId = await StartRunAsync();

        var decisionIds = new List<string>();
        for (var i = 1; i <= 3; i++)
        {
            var result = await _client.CallToolAsync(
                "outreach_record_decision",
                new Dictionary<string, object?>
                {
                    ["runId"] = runId,
                    ["decisionType"] = "ScoreCompany",
                    ["target"] = $"Azienda:{Guid.NewGuid()}",
                    ["chosen"] = $"{60 + i}",
                    ["reasoning"] = $"motivo #{i}",
                    ["confidence"] = 0.6
                }!);
            Assert.NotEqual(true, result.IsError);
            var json = GetJson(result);
            Assert.Equal(i, json.GetProperty("sequenceNumber").GetInt32());
            decisionIds.Add(json.GetProperty("id").GetString()!);
        }

        var predictionResult = await _client.CallToolAsync(
            "outreach_record_prediction",
            new Dictionary<string, object?>
            {
                ["decisionId"] = decisionIds[0],
                ["predictionType"] = "ReplyProbability",
                ["predictedValue"] = 0.35,
                ["horizonDays"] = 7
            }!);
        Assert.NotEqual(true, predictionResult.IsError);

        var completeResult = await _client.CallToolAsync(
            "outreach_complete_run", new Dictionary<string, object?> { ["runId"] = runId, ["summaryText"] = "3 aziende valutate" }!);
        Assert.NotEqual(true, completeResult.IsError);
        Assert.Equal("Completato", GetJson(completeResult).GetProperty("status").GetString());

        var getRunResult = await _client.CallToolAsync("outreach_get_run", new Dictionary<string, object?> { ["runId"] = runId }!);
        Assert.NotEqual(true, getRunResult.IsError);
        var getRunJson = GetJson(getRunResult);
        Assert.Equal(3, getRunJson.GetProperty("run").GetProperty("decisionsCount").GetInt32());
        var decisions = getRunJson.GetProperty("decisions").EnumerateArray().ToList();
        Assert.Equal(3, decisions.Count);
        Assert.Equal([1, 2, 3], decisions.Select(d => d.GetProperty("sequenceNumber").GetInt32()));

        var verifyResult = await _client.CallToolAsync("outreach_verify_audit_chain", new Dictionary<string, object?>()!);
        Assert.NotEqual(true, verifyResult.IsError);
        Assert.True(GetJson(verifyResult).GetProperty("ok").GetBoolean());
    }

    [Fact]
    public async Task CompleteRun_OnAlreadyCompletedRun_IsErrorNotSilent()
    {
        var runId = await StartRunAsync();
        await _client.CallToolAsync("outreach_complete_run", new Dictionary<string, object?> { ["runId"] = runId, ["summaryText"] = "fatto" }!);

        var second = await _client.CallToolAsync("outreach_complete_run", new Dictionary<string, object?> { ["runId"] = runId, ["summaryText"] = "di nuovo" }!);

        Assert.Equal(true, second.IsError);
    }

    [Fact]
    public async Task RecordDecision_OnCompletedRun_IsError()
    {
        var runId = await StartRunAsync();
        await _client.CallToolAsync("outreach_complete_run", new Dictionary<string, object?> { ["runId"] = runId, ["summaryText"] = "fatto" }!);

        var result = await _client.CallToolAsync(
            "outreach_record_decision",
            new Dictionary<string, object?>
            {
                ["runId"] = runId,
                ["decisionType"] = "Skip",
                ["target"] = "Contact:11111111-1111-1111-1111-111111111111",
                ["chosen"] = "skip",
                ["reasoning"] = "motivo",
                ["confidence"] = 0.5
            }!);

        Assert.Equal(true, result.IsError);
    }

    [Fact]
    public async Task FailRun_SetsErrorStatus()
    {
        var runId = await StartRunAsync();

        var result = await _client.CallToolAsync(
            "outreach_fail_run", new Dictionary<string, object?> { ["runId"] = runId, ["error"] = "timeout verso la fonte" }!);

        Assert.NotEqual(true, result.IsError);
        Assert.Equal("Fallito", GetJson(result).GetProperty("status").GetString());
    }

    [Fact]
    public async Task GetDecisionChain_FindsDecisionByContactTarget()
    {
        var runId = await StartRunAsync();
        var contactId = Guid.NewGuid().ToString();

        await _client.CallToolAsync(
            "outreach_record_decision",
            new Dictionary<string, object?>
            {
                ["runId"] = runId,
                ["decisionType"] = "PickAngle",
                ["target"] = $"Contact:{contactId}",
                ["chosen"] = "carenza-personale",
                ["reasoning"] = "annunci aperti",
                ["confidence"] = 0.7
            }!);

        var chainResult = await _client.CallToolAsync("outreach_get_decision_chain", new Dictionary<string, object?> { ["contactId"] = contactId }!);

        Assert.NotEqual(true, chainResult.IsError);
        var chain = GetJson(chainResult).EnumerateArray().ToList();
        var found = Assert.Single(chain);
        Assert.Equal($"Contact:{contactId}", found.GetProperty("target").GetString());
    }

    [Fact]
    public async Task ListRuns_FiltersByStatus()
    {
        var openRunId = await StartRunAsync();
        var closedRunId = await StartRunAsync();
        await _client.CallToolAsync("outreach_complete_run", new Dictionary<string, object?> { ["runId"] = closedRunId, ["summaryText"] = "fatto" }!);

        var result = await _client.CallToolAsync("outreach_list_runs", new Dictionary<string, object?> { ["status"] = "InCorso" }!);

        Assert.NotEqual(true, result.IsError);
        var json = GetJson(result);
        Assert.Contains(json.GetProperty("items").EnumerateArray(), r => r.GetProperty("id").GetString() == openRunId);
        Assert.DoesNotContain(json.GetProperty("items").EnumerateArray(), r => r.GetProperty("id").GetString() == closedRunId);
    }

    [Fact]
    public async Task CalibrationReport_NoPredictions_ReturnsZeroSampleReportsNotError()
    {
        var result = await _client.CallToolAsync(
            "outreach_calibration_report", new Dictionary<string, object?> { ["predictionType"] = "ReplyProbability" }!);

        Assert.NotEqual(true, result.IsError);
        var reports = GetJson(result).EnumerateArray().ToList();
        var report = Assert.Single(reports);
        Assert.Equal(0, report.GetProperty("sampleCount").GetInt32());
    }

    // R14: ogni tool nuovo invocato con i soli parametri obbligatori (opzionali OMESSI, non null) non deve fallire il marshalling.
    [Fact]
    public async Task NewTools_OmittingOptionalParameters_DoNotFailMarshalling()
    {
        var startRun = await _client.CallToolAsync(
            "outreach_start_run", new Dictionary<string, object?> { ["runType"] = "Sourcing", ["role"] = "Sourcer" }!);
        Assert.NotEqual(true, startRun.IsError);
        var runId = GetJson(startRun).GetProperty("id").GetString()!;

        var recordDecision = await _client.CallToolAsync(
            "outreach_record_decision",
            new Dictionary<string, object?>
            {
                ["runId"] = runId,
                ["decisionType"] = "Skip",
                ["target"] = "Contact:11111111-1111-1111-1111-111111111111",
                ["chosen"] = "skip",
                ["reasoning"] = "motivo",
                ["confidence"] = 0.5
            }!);
        Assert.NotEqual(true, recordDecision.IsError);
        var decisionId = GetJson(recordDecision).GetProperty("id").GetString()!;

        var recordPrediction = await _client.CallToolAsync(
            "outreach_record_prediction",
            new Dictionary<string, object?>
            {
                ["decisionId"] = decisionId,
                ["predictionType"] = "ReplyProbability",
                ["predictedValue"] = 0.5,
                ["horizonDays"] = 7
            }!);
        Assert.NotEqual(true, recordPrediction.IsError);

        var getRun = await _client.CallToolAsync("outreach_get_run", new Dictionary<string, object?> { ["runId"] = runId }!);
        Assert.NotEqual(true, getRun.IsError);

        var listRuns = await _client.CallToolAsync("outreach_list_runs", new Dictionary<string, object?>()!);
        Assert.NotEqual(true, listRuns.IsError);

        var getChain = await _client.CallToolAsync(
            "outreach_get_decision_chain", new Dictionary<string, object?> { ["contactId"] = "11111111-1111-1111-1111-111111111111" }!);
        Assert.NotEqual(true, getChain.IsError);

        var verify = await _client.CallToolAsync("outreach_verify_audit_chain", new Dictionary<string, object?>()!);
        Assert.NotEqual(true, verify.IsError);

        var calibration = await _client.CallToolAsync("outreach_calibration_report", new Dictionary<string, object?>()!);
        Assert.NotEqual(true, calibration.IsError);

        var completeRun = await _client.CallToolAsync(
            "outreach_complete_run", new Dictionary<string, object?> { ["runId"] = runId, ["summaryText"] = "fatto" }!);
        Assert.NotEqual(true, completeRun.IsError);

        var secondRun = await StartRunAsync();
        var failRun = await _client.CallToolAsync(
            "outreach_fail_run", new Dictionary<string, object?> { ["runId"] = secondRun, ["error"] = "errore" }!);
        Assert.NotEqual(true, failRun.IsError);
    }

    private static JsonElement GetJson(CallToolResult result)
    {
        var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        return JsonDocument.Parse(text).RootElement;
    }
}
