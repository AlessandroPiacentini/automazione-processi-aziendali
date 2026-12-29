using Xunit;
using static GECO.Omni.Workforce.Orchestration.Tests.Harness;

namespace GECO.Omni.Workforce.Orchestration.Tests;

/// <summary>Il cancello fra Runner e Scheduler (Fase 2): un task nuovo parte solo se ammesso; senza cancello nulla cambia.</summary>
public sealed class TaskGateTests : IDisposable
{
    private sealed class Gate(Func<TaskAdmissionRequest, TaskAdmission> decide) : ITaskGate
    {
        public List<TaskAdmissionRequest> Asked { get; } = [];
        public List<(string Id, bool Success)> Closed { get; } = [];

        public ValueTask<TaskAdmission> AdmitAsync(TaskAdmissionRequest request, CancellationToken ct = default)
        {
            Asked.Add(request);
            return ValueTask.FromResult(decide(request));
        }

        public ValueTask<string?> LocateAsync(string taskId, CancellationToken ct = default) => ValueTask.FromResult<string?>(null);

        public ValueTask ClosedAsync(string taskId, bool success, string? note, CancellationToken ct = default)
        {
            Closed.Add((taskId, success));
            return ValueTask.CompletedTask;
        }
    }

    private readonly Harness _h = new();
    private readonly ScriptedRuntime _rt;

    public TaskGateTests() => _rt = new ScriptedRuntime(_h);

    public void Dispose() => _h.Dispose();

    private AgentTaskRunner Runner(ITaskGate? gate) =>
        new(_h.Bus, _h.Registry, _h.Provisioner, _rt, _h.Sessions, _h.Threads, _h.Outcomes, _h.Budget, _h.Audit, _h.Plan, _h.Clock, new RunnerOptions { MaxConcurrentTurns = 2 }, pause: _h.Pause, gate: gate);

    private static string Complete() => """{"esito":"Fatto","motivazione":"Compito svolto come richiesto"}""";

    [Fact]
    public async Task Il_cancello_riceve_i_requisiti_del_manifest_e_il_task_ammesso_gira_e_viene_chiuso()
    {
        var id = await _h.QueueTaskAsync(Cal, "Leggi l'agenda");
        var gate = new Gate(_ => TaskAdmission.Admit);
        _rt.Script = async (_, session) =>
        {
            await _rt.Call(session, "complete_task", Complete());
            return new AgentRunResult { IsError = false, Turns = 1, Usage = new TokenUsage(10, 5, 0, 0) };
        };

        await Runner(gate).RunOnceAsync();

        var asked = Assert.Single(gate.Asked);
        Assert.Equal((id, "ops.calendario", "personale"), (asked.TaskId, asked.AgentId, asked.Tenant));
        Assert.Contains("claude-code", asked.Requirements);
        Assert.Contains("connettore:google-calendar", asked.Requirements);
        Assert.Equal("queue", asked.OnOffline);
        Assert.Equal(TimeSpan.FromHours(2), asked.Sla);
        Assert.Single(_rt.Requests);
        Assert.Equal([(id, true)], gate.Closed);
    }

    [Fact]
    public async Task Un_task_in_attesa_non_parte_resta_sul_bus_e_si_riprova_dopo_l_intervallo()
    {
        await _h.QueueTaskAsync(Cal, "Leggi l'agenda");
        var open = false;
        var gate = new Gate(_ => open ? TaskAdmission.Admit : TaskAdmission.Wait(TimeSpan.FromSeconds(5)));
        _rt.Script = async (_, session) =>
        {
            await _rt.Call(session, "complete_task", Complete());
            return new AgentRunResult { IsError = false, Turns = 1, Usage = new TokenUsage(10, 5, 0, 0) };
        };
        var runner = Runner(gate);

        await runner.RunOnceAsync();
        Assert.Empty(_rt.Requests);                 // nessun turno
        Assert.Empty(gate.Closed);
        await runner.RunOnceAsync();
        Assert.Empty(_rt.Requests);                 // ancora in attesa: il messaggio non è disponibile prima dell'intervallo

        open = true;
        _h.Clock.Advance(TimeSpan.FromSeconds(6));
        await runner.RunOnceAsync();
        Assert.Single(_rt.Requests);                // il messaggio non si è perso
        Assert.Single(gate.Closed);
    }

    [Fact]
    public async Task Un_task_rifiutato_dal_cancello_fallisce_verso_il_committente_senza_turno()
    {
        await _h.QueueTaskAsync(Cal, "Leggi l'agenda");
        var gate = new Gate(_ => TaskAdmission.Reject("nessun nodo ha il connettore del calendario"));

        await Runner(gate).RunOnceAsync();

        Assert.Empty(_rt.Requests);
        var toUser = await _h.Bus.LeaseAsync(AddressKind.User, 10, TimeSpan.FromMinutes(1));
        var fail = Assert.Single(toUser, m => m.Type == MessageType.Fail);
        Assert.Contains("connettore del calendario", fail.Payload.GetProperty("errore").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Le_risposte_ai_thread_aperti_non_passano_dal_cancello_e_il_task_si_chiude_una_volta_sola()
    {
        var id = await _h.QueueTaskAsync(Cal, "Sposta l'evento");
        var gate = new Gate(_ => TaskAdmission.Admit);
        _rt.Script = async (_, session) =>
        {
            Assert.True((await _rt.Call(session, "ask_user", """{"domanda":"Alle 15 o alle 16?","opzioni":["15","16"]}""")).Ok);
            return new AgentRunResult { IsError = false, Turns = 1, Usage = new TokenUsage(10, 5, 0, 0) };
        };
        var runner = Runner(gate);
        await runner.RunOnceAsync();
        Assert.Single(gate.Asked);
        Assert.Empty(gate.Closed); // in attesa del CEO: il task non è chiuso, lo slot resta occupato

        var ask = Assert.Single(await _h.Bus.LeaseAsync(AddressKind.User, 10, TimeSpan.FromMinutes(1)), m => m.Type == MessageType.Ask);
        await _h.Bus.PublishAsync(new BusMessage(Ids.New("msg"), ask.TraceId, Ids.New("spn"), null, ask.CorrelationId, "personale", BusAddress.User, BusAddress.Agent("ops.calendario"),
            MessageType.Answer, NotificationPriority.Normal, TrustLevel.Internal, J("""{"risposta":"16"}"""), null, null, null, T0));
        _rt.Script = async (_, session) =>
        {
            await _rt.Call(session, "get_pending");
            await _rt.Call(session, "complete_task", Complete());
            return new AgentRunResult { IsError = false, Turns = 1, Usage = new TokenUsage(10, 5, 0, 0) };
        };

        await runner.RunOnceAsync();

        Assert.Equal(2, _rt.Requests.Count);     // il turno di ripresa c'è stato
        Assert.Single(gate.Asked);                // ma senza chiedere di nuovo il permesso
        Assert.Equal([(id, true)], gate.Closed);  // e il task si è chiuso una volta sola, con lo stesso id
    }

    [Fact]
    public async Task Un_task_fallito_dall_agente_chiude_il_cancello_come_fallito()
    {
        var id = await _h.QueueTaskAsync(Cal, "Leggi l'agenda");
        var gate = new Gate(_ => TaskAdmission.Admit);
        _rt.Script = async (_, session) =>
        {
            await _rt.Call(session, "fail_task", """{"errore":"calendario non raggiungibile","recuperabile":false}""");
            return new AgentRunResult { IsError = false, Turns = 1, Usage = new TokenUsage(10, 5, 0, 0) };
        };

        await Runner(gate).RunOnceAsync();

        Assert.Equal([(id, false)], gate.Closed);
    }

    [Fact]
    public async Task Senza_cancello_il_comportamento_e_quello_di_Fase_1()
    {
        await _h.QueueTaskAsync(Cal, "Leggi l'agenda");
        _rt.Script = async (_, session) =>
        {
            await _rt.Call(session, "complete_task", Complete());
            return new AgentRunResult { IsError = false, Turns = 1, Usage = new TokenUsage(10, 5, 0, 0) };
        };

        await Runner(null).RunOnceAsync();

        Assert.Single(_rt.Requests);
    }
}
