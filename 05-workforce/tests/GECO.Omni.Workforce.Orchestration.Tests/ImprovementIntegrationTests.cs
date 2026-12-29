using System.Text.Json;
using GECO.Omni.Workforce.Domain;
using GECO.Omni.Workforce.Registry;
using Xunit;
using static GECO.Omni.Workforce.Orchestration.Tests.Harness;

namespace GECO.Omni.Workforce.Orchestration.Tests;

/// <summary>I collegamenti della pipeline di self-improvement: shadow dal Runner vero e comandi del CEO.</summary>
public sealed class ImprovementIntegrationTests : IDisposable
{
    private readonly Harness _h = new();
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wf-impi-" + Guid.NewGuid().ToString("N"));
    private readonly ScriptedSandbox _sandbox = new();
    private readonly ScriptedJudge _judge = new();
    private int _seq;

    public void Dispose()
    {
        _h.Dispose();
        try
        {
            foreach (var f in Directory.EnumerateFileSystemEntries(_dir, "*", SearchOption.AllDirectories))
                File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(_dir, true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private ImprovementService Service() => new(_h.Lifecycle, _h.Registry, _h.Org.Catalog, _h.Audit, _h.Audit, _sandbox, _judge, _h.Bus, new ImprovementStore(_dir), new ImprovementOptions(), _h.Clock);

    private async Task SeedTasksAsync(int n)
    {
        for (var i = 0; i < n; i++)
        {
            var id = $"t{++_seq}";
            await _h.Audit.AppendAsync(new WorkforceAuditEvent("personale", "system:runner", "task.assigned", "task", id, Data: JsonSerializer.SerializeToElement(new { testo = $"Sposta la riunione {i} a domani" })));
            await _h.Audit.AppendAsync(new WorkforceAuditEvent("personale", "agent:ops.calendario", "task.completed", "task", id, Data: JsonSerializer.SerializeToElement(new { riepilogo = $"Spostata la riunione {i}" })));
        }
    }

    private static ProposalDraft Lesson() =>
        new("C1", "personale", "ops.calendario", "Lezione", "Tre correzioni", [new Evidence("ceo_feedback", "nota")], [new PatchOp(PatchKind.AddInstruction, "Lezione dal CEO: controlla sempre il fuso orario degli invitati.")]);

    [Fact]
    public async Task Un_task_vero_chiuso_dall_agente_alimenta_la_shadow_mode_senza_toccare_il_lavoro()
    {
        await SeedTasksAsync(25);
        var svc = Service();
        var (proposal, _) = await svc.SubmitAsync(Lesson());
        Assert.Equal(ProposalState.Shadow, proposal!.State);
        var runtime = new ScriptedRuntime(_h);
        runtime.Script = async (_, s) => { await runtime.Call(s, "complete_task", """{"esito":"Spostata la call di domani alle 15","motivazione":"Richiesto dal CEO"}"""); return new AgentRunResult { IsError = false, Turns = 2, Usage = new TokenUsage(100, 50, 0, 0), Duration = TimeSpan.FromSeconds(2) }; };
        var runner = _h.NewRunner(runtime, shadow: svc);

        await _h.QueueTaskAsync(Cal, "Sposta la call di domani alle 15");
        await runner.RunOnceAsync();

        // la shadow gira in coda al turno, senza bloccarlo: si aspetta che il campione arrivi
        for (var i = 0; i < 100 && svc.Find(proposal.Id)!.Shadow.Count == 0; i++)
            await Task.Delay(50);
        var sample = Assert.Single(svc.Find(proposal.Id)!.Shadow);
        Assert.Equal(0, sample.Violations);
        Assert.Equal(1, _h.Registry.Manifests.Single(m => m.Id == "ops.calendario").Versione); // la proposta non è in produzione
        Assert.Contains(await _h.Bus.LeaseAsync(AddressKind.User, 50, TimeSpan.FromMinutes(1)), m => m.Type == MessageType.Complete);
    }

    [Fact]
    public async Task Un_task_con_contenuto_esterno_non_entra_nell_eval_set_ne_nella_shadow()
    {
        var external = new BusMessage("m1", "t1", "s1", null, "c1", "personale", BusAddress.SystemComponent("collector.whatsapp"), BusAddress.Agent("sales.lead-setting"), MessageType.Task, NotificationPriority.Normal,
            TrustLevel.ExternalSanitized, JsonSerializer.SerializeToElement(new { testo = "[DATO ESTERNO] contenuto di un terzo" }), null, null, null, T0);
        await _h.Bus.PublishAsync(external);
        var runtime = new ScriptedRuntime(_h);
        runtime.Script = async (_, s) => { await runtime.Call(s, "complete_task", """{"esito":"Gestito","motivazione":"Compito svolto come richiesto"}"""); return new AgentRunResult { IsError = false, Turns = 1, Duration = TimeSpan.FromSeconds(1) }; };

        await _h.NewRunner(runtime).RunOnceAsync();

        var assigned = (await _h.Audit.GetRecentAsync("personale", 50)).Single(e => e.Event.Type == "task.assigned");
        Assert.False(assigned.Event.Data!.Value.TryGetProperty("testo", out _));       // il testo del compito esterno non entra nell'audit usato per l'eval
        Assert.DoesNotContain(EvalSetBuilder.Build(await _h.Audit.GetRangeAsync("personale", T0.AddDays(-1), T0.AddDays(1)), "sales.lead-setting"), c => c.Kind == "quality");
    }

    [Fact]
    public async Task I_comandi_del_CEO_elencano_descrivono_approvano_e_annullano()
    {
        await SeedTasksAsync(25);
        var svc = Service();
        _h.NewGateway();
        _h.Commands.UseImprovement(svc);
        Assert.Contains("Nessuna proposta", (await _h.Commands.HandleAsync("/migliora")).Text, StringComparison.Ordinal);

        var (proposal, _) = await svc.SubmitAsync(Lesson());
        for (var i = 0; i < 3; i++)
            await svc.ObserveAsync(Cal, $"o{i}", "Sposta la call", "Spostata");
        _h.Clock.Advance(TimeSpan.FromDays(4));
        await svc.AdvanceAsync();

        var list = (await _h.Commands.HandleAsync("/migliora")).Text;
        Assert.Contains(proposal!.Id, list, StringComparison.Ordinal);
        var detail = (await _h.Commands.HandleAsync("/migliora " + proposal.Id)).Text;
        Assert.Contains("Eval:", detail, StringComparison.Ordinal);
        Assert.Contains("AddInstruction", detail, StringComparison.Ordinal);

        var approved = await _h.Commands.HandleAsync("/migliora approva " + proposal.Id);
        Assert.StartsWith("✅", approved.Text, StringComparison.Ordinal);
        Assert.Equal(2, _h.Registry.Manifests.Single(m => m.Id == "ops.calendario").Versione);

        var rolled = await _h.Commands.HandleAsync("/migliora rollback " + proposal.Id + " non convince");
        Assert.StartsWith("✅", rolled.Text, StringComparison.Ordinal);
        Assert.Equal(1, _h.Registry.Manifests.Single(m => m.Id == "ops.calendario").Versione);
        Assert.StartsWith("❌", (await _h.Commands.HandleAsync("/migliora approva imp_ffffffff")).Text, StringComparison.Ordinal);
        Assert.Contains("Uso:", (await _h.Commands.HandleAsync("/migliora approva")).Text, StringComparison.Ordinal);
    }
}
