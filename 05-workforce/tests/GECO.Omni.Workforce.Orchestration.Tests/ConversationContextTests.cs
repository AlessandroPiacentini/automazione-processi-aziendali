using GECO.Omni.Workforce.Domain;
using Xunit;
using static GECO.Omni.Workforce.Orchestration.Tests.Harness;

namespace GECO.Omni.Workforce.Orchestration.Tests;

/// <summary>Emersi dal primo uso vero: «spostalo alle 10» senza contesto, e un'approvazione che arrivava a un agente che aveva già chiuso il compito.</summary>
public sealed class ConversationContextTests : IDisposable
{
    private readonly Harness _h = new();
    private readonly ScriptedRuntime _rt;

    public ConversationContextTests() => _rt = new ScriptedRuntime(_h);

    public void Dispose() => _h.Dispose();

    private static AgentRunResult Done() => new() { IsError = false, Turns = 2, Usage = new TokenUsage(100, 50, 0, 0), Duration = TimeSpan.FromSeconds(2) };

    [Fact]
    public async Task Un_messaggio_di_seguito_del_CEO_porta_con_se_gli_scambi_recenti_con_quell_agente()
    {
        await _h.QueueTaskAsync(Cal, "Crea un evento personale domani alle 9 chiamato Prova");
        _rt.Script = async (_, s) => { await _rt.Call(s, "complete_task", """{"esito":"Creato l'evento Prova domani alle 9","motivazione":"Richiesto dal CEO"}"""); return Done(); };
        var runner = _h.NewRunner(_rt);
        await runner.RunOnceAsync();

        await _h.QueueTaskAsync(Cal, "spostalo alle 10");
        _rt.Script = async (_, s) => { await _rt.Call(s, "complete_task", """{"esito":"Spostato","motivazione":"Richiesto dal CEO"}"""); return Done(); };
        await runner.RunOnceAsync();

        var prompt = _rt.Requests[1].Prompt;
        Assert.Contains("spostalo alle 10", prompt, StringComparison.Ordinal);
        Assert.Contains("Crea un evento personale domani alle 9 chiamato Prova", prompt, StringComparison.Ordinal);
        Assert.Contains("Creato l'evento Prova domani alle 9", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Il_primo_messaggio_non_ha_contesto_e_quello_di_un_altro_agente_non_si_mescola()
    {
        await _h.QueueTaskAsync(Developer, "Sistema il bug nel filtro");
        _rt.Script = async (_, s) => { await _rt.Call(s, "complete_task", """{"esito":"Bug sistemato nel filtro","motivazione":"Richiesto dal CEO"}"""); return Done(); };
        var runner = _h.NewRunner(_rt);
        // ops.dev ha un workspace: nel test il provider è finto (Harness.Workspaces)
        await runner.RunOnceAsync();

        await _h.QueueTaskAsync(Cal, "Che appuntamenti ho oggi?");
        await runner.RunOnceAsync();

        Assert.DoesNotContain("Contesto", _rt.Requests[^1].Prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("Bug sistemato", _rt.Requests[^1].Prompt, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Con_un_approvazione_aperta_complete_task_e_rifiutato_e_il_turno_riprende_con_la_richiesta_originale()
    {
        await _h.QueueTaskAsync(Cal, "Sposta la riunione alle 10");
        const string tool = "mcp__claude_ai_Google_Calendar__update_event";
        const string args = """{"eventId":"abc123","startTime":"2026-11-18T10:00:00"}""";
        string? refusal = null;
        _rt.Script = async (_, s) =>
        {
            Assert.True((await _rt.Call(s, "request_approval", $$"""{"tool":"{{tool}}","args":{{args}},"anteprima":"Sposta Prova alle 10","motivazione":"Richiesto dal CEO"}""")).Ok);
            var early = await _rt.Call(s, "complete_task", """{"esito":"In attesa","motivazione":"Ho chiesto l'approvazione"}""");
            refusal = early.Ok ? null : early.Text;
            return Done();
        };
        var runner = _h.NewRunner(_rt);
        await runner.RunOnceAsync();
        Assert.NotNull(refusal);
        Assert.Contains("approvazione ancora aperta", refusal, StringComparison.Ordinal);

        var request = Assert.Single(await _h.Bus.ListOpenRequestsAsync("personale"));
        Assert.True(await _h.Approvals.DecideAsync(request.CorrelationId!, ApprovalStatus.Approved, "ceo", null, T0));
        await _h.Bus.PublishAsync(new BusMessage(Ids.New("msg"), request.TraceId, Ids.New("spn"), null, request.CorrelationId, "personale", BusAddress.User, BusAddress.Agent("ops.calendario"),
            MessageType.ApprovalResult, NotificationPriority.Normal, TrustLevel.Internal, J("""{"esito":"approvato"}"""), null, null, null, T0));
        _rt.Script = async (_, s) => { await _rt.Call(s, "complete_task", """{"esito":"Spostato","motivazione":"Approvato dal CEO"}"""); return Done(); };
        await runner.RunOnceAsync();

        var resumed = _rt.Requests[^1];
        Assert.True(resumed.ResumeSession);                                            // la stessa sessione: il filo non si perde
        Assert.Contains("abc123", resumed.Prompt, StringComparison.Ordinal);           // e il prompt porta comunque l'azione approvata
        Assert.Contains("Sposta Prova alle 10", resumed.Prompt, StringComparison.Ordinal);
    }
}
