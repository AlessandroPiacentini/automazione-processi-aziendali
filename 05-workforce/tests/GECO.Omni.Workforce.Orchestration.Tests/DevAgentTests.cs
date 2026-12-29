using Xunit;
using static GECO.Omni.Workforce.Orchestration.Tests.Harness;

namespace GECO.Omni.Workforce.Orchestration.Tests;

/// <summary>Un agente di sviluppo nel Runner: worktree del task, radice nella sessione, report con il diff (ADR-013).</summary>
public sealed class DevAgentTests : IDisposable
{
    private sealed class FakeWorkspaces(string root) : IWorkspaceProvider
    {
        public List<(string Repo, string BaseRef, string Thread)> Prepared { get; } = [];
        public WorkspaceChanges Changes { get; set; } = new(true, "Commit:\nabc1234 aggiunge X\n App.cs | 1 +", "+class App { int X; }", false);

        public ValueTask<WorkspaceLease> PrepareAsync(AgentIdentity agent, string agentDirectory, string repoName, string baseRef, string thread, CancellationToken ct = default, string? nodeId = null)
        {
            Prepared.Add((repoName, baseRef, thread));
            var path = Path.Combine(root, "wt-" + Prepared.Count);
            Directory.CreateDirectory(path);
            return ValueTask.FromResult(new WorkspaceLease(path, "workforce/ops.dev/t1", "abc1234"));
        }

        public ValueTask<WorkspaceChanges> DescribeChangesAsync(WorkspaceLease lease, CancellationToken ct = default) => ValueTask.FromResult(Changes);
    }

    private readonly Harness _h = new();
    private readonly ScriptedRuntime _rt;

    public DevAgentTests() => _rt = new ScriptedRuntime(_h);

    public void Dispose() => _h.Dispose();

    private static string Complete(string esito) => $$"""{"esito":"{{esito}}","motivazione":"Compito svolto come richiesto"}""";

    [Fact]
    public async Task Il_turno_gira_nel_worktree_del_task_e_la_sessione_porta_la_radice_che_confina_i_file()
    {
        var fake = new FakeWorkspaces(_h.Directory);
        _h.Workspaces = fake;
        await _h.QueueTaskAsync(Developer, "Aggiungi il campo X");
        _rt.Script = async (request, session) =>
        {
            await _rt.Call(session, "complete_task", Complete("Fatto"));
            return new AgentRunResult { IsError = false, Turns = 2, Usage = new TokenUsage(100, 50, 0, 0) };
        };

        await _h.NewRunner(_rt).RunOnceAsync();

        var (repo, baseRef, _) = Assert.Single(fake.Prepared);
        Assert.Equal(("sandbox", "HEAD"), (repo, baseRef));
        var request = Assert.Single(_rt.Requests);
        Assert.Equal(Path.Combine(_h.Directory, "wt-1"), request.WorkingDirectory);
        Assert.Equal(request.WorkingDirectory, Assert.Single(_rt.SessionsSeenDuring)!.WorkspaceRoot);
        Assert.Contains("Bash", request.BuiltInTools);
        Assert.Contains("Write", request.BuiltInTools);
        Assert.Contains("Grep", request.BuiltInTools);
        Assert.DoesNotContain("WebSearch", request.BuiltInTools);
    }

    [Fact]
    public async Task I_permessi_statici_del_runtime_non_includono_rete_ne_tool_non_previsti_e_l_hook_resta_attivo()
    {
        _h.Workspaces = new FakeWorkspaces(_h.Directory);
        await _h.QueueTaskAsync(Developer, "Aggiungi il campo X");
        _rt.Script = async (_, session) =>
        {
            await _rt.Call(session, "complete_task", Complete("Fatto"));
            return new AgentRunResult { IsError = false, Turns = 1, Usage = new TokenUsage(1, 1, 0, 0) };
        };

        await _h.NewRunner(_rt).RunOnceAsync();

        var settings = File.ReadAllText(Path.Combine(Assert.Single(_rt.Requests).ManagedConfigDirectory, "settings.json"));
        Assert.Contains("Bash(git *)", settings, StringComparison.Ordinal);
        Assert.Contains("\"Write\"", settings, StringComparison.Ordinal);
        Assert.Contains("PreToolUse", settings, StringComparison.Ordinal);
        Assert.DoesNotContain("WebFetch", settings, StringComparison.Ordinal);
        Assert.DoesNotContain("WebSearch", settings, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_task_concluso_il_ceo_riceve_ramo_modifiche_e_diff_senza_che_nulla_sia_pubblicato()
    {
        _h.Workspaces = new FakeWorkspaces(_h.Directory);
        await _h.QueueTaskAsync(Developer, "Aggiungi il campo X");
        _rt.Script = async (_, session) =>
        {
            await _rt.Call(session, "complete_task", Complete("Campo aggiunto, build e test verdi"));
            return new AgentRunResult { IsError = false, Turns = 2, Usage = new TokenUsage(100, 50, 0, 0) };
        };

        await _h.NewRunner(_rt).RunOnceAsync();

        var toUser = await _h.Bus.LeaseAsync(AddressKind.User, 50, TimeSpan.FromMinutes(5));
        var report = Assert.Single(toUser, m => m.Type == MessageType.Notify);
        var text = report.Payload.GetProperty("testo").GetString()!;
        Assert.Contains("workforce/ops.dev/t1", text, StringComparison.Ordinal);
        Assert.Contains("Campo aggiunto", text, StringComparison.Ordinal);
        Assert.Contains("+class App { int X; }", text, StringComparison.Ordinal);
        Assert.Contains("per il push serve la tua approvazione", text, StringComparison.Ordinal);
        Assert.Contains(toUser, m => m.Type == MessageType.Complete);
    }

    [Fact]
    public async Task Un_task_fallito_non_manda_il_report_con_il_diff()
    {
        _h.Workspaces = new FakeWorkspaces(_h.Directory);
        await _h.QueueTaskAsync(Developer, "Aggiungi il campo X");
        _rt.Script = async (_, session) =>
        {
            await _rt.Call(session, "fail_task", """{"errore":"i test non passano","recuperabile":false}""");
            return new AgentRunResult { IsError = false, Turns = 2, Usage = new TokenUsage(100, 50, 0, 0) };
        };

        await _h.NewRunner(_rt).RunOnceAsync();

        var toUser = await _h.Bus.LeaseAsync(AddressKind.User, 50, TimeSpan.FromMinutes(5));
        Assert.DoesNotContain(toUser, m => m.Type == MessageType.Notify && m.Payload.GetProperty("testo").GetString()!.Contains("diff", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Senza_un_provider_di_worktree_l_agente_non_parte_e_non_lavora_nel_repository_principale()
    {
        _h.Workspaces = null;
        await _h.QueueTaskAsync(Developer, "Aggiungi il campo X");

        try { await _h.NewRunner(_rt).RunOnceAsync(); }
        catch (InvalidOperationException) { /* il Runner può propagare o rimettere in coda: l'importante è che nessun turno parta */ }

        Assert.Empty(_rt.Requests);
    }
}
