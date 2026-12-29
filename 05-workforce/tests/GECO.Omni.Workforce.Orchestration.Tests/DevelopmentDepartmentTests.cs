using System.Text.Json;
using GECO.Omni.Workforce.Domain;
using GECO.Omni.Workforce.Registry;
using Xunit;
using static GECO.Omni.Workforce.Orchestration.Tests.Harness;

namespace GECO.Omni.Workforce.Orchestration.Tests;

/// <summary>
/// Acceptance di Fase 4 (doc 12): un reparto di sviluppo con git vero, verifiche eseguite dal codice, verdetti dei ruoli designati, DoD e merge con il ✅ del CEO.
/// I comandi di build e test sono file XML copiati dal repository (il ramo decide l'esito), così i risultati sono quelli veri del ramo.
/// </summary>
public sealed class DevelopmentDepartmentTests : IDisposable
{
    private static readonly bool Windows = OperatingSystem.IsWindows();
    private readonly Harness _h = new();
    private readonly TestRepo _repo = new();

    private static readonly AgentIdentity Pm = new("gecoomni.pm", "geco-omni");
    private static readonly AgentIdentity Tl = new("gecoomni.techlead", "geco-omni");
    private static readonly AgentIdentity Td = new("gecoomni.testdesigner", "geco-omni");
    private static readonly AgentIdentity Tr = new("gecoomni.testrunner", "geco-omni");
    private static readonly AgentIdentity Sr = new("gecoomni.security", "geco-omni");
    private static readonly AgentIdentity Kk = new("gecoomni.knowledge", "geco-omni");
    private static readonly AgentIdentity Dev = new("gecoomni.dev1", "geco-omni");

    public void Dispose()
    {
        _repo.Dispose();
        _h.Dispose();
    }

    private static string Junit(params (string Name, bool Ok)[] tests) =>
        "<testsuite>" + string.Concat(tests.Select(t => t.Ok ? $"<testcase classname=\"S\" name=\"{t.Name}\"/>" : $"<testcase classname=\"S\" name=\"{t.Name}\"><failure>no</failure></testcase>")) + "</testsuite>";

    private static string Copy(string file) => Windows ? $"copy {file} \"{{results}}\\{file}\" >nul" : $"cp {file} \"{{results}}/{file}\"";

    private const string Cobertura = "<coverage><packages><package><classes><class filename=\"src/Calc.cs\"><lines><line number=\"1\" hits=\"1\"/><line number=\"2\" hits=\"1\"/><line number=\"3\" hits=\"1\"/><line number=\"4\" hits=\"1\"/></lines></class></classes></package></packages></coverage>";

    private async Task SetUpAsync(bool operational = true)
    {
        _repo.Write("results.xml", Junit(("A", true), ("B", true)));
        _repo.Write("src/Calc.cs", "riga1\nriga2\n");
        _repo.Commit("base");
        _repo.Git("checkout", "-q", "-b", "parcheggio"); // main non è in uso in nessuna cartella: il merge può aggiornarlo
        var parameters = new DepartmentParameters("geco-omni", "GECO Omni", TenantKind.Internal, TenantIsolation.None, "C# .NET 10",
            new RepositoryDefinition("omni", _repo.Path, "main", "git --version", Copy("results.xml"), Copy("accept.xml"), Copy("cobertura.xml")), "feature/* → main", 1, 1_000_000, 70);
        var created = await _h.Lifecycle.CreateDepartmentAsync(parameters, LifecycleActor.Ceo);
        Assert.True(created.Ok, created.Message + string.Join("; ", created.Errors));
        Assert.True((await _h.Lifecycle.SetTenantStatusAsync("geco-omni", TenantStatus.Onboarding, LifecycleActor.Ceo)).Ok);

        var baseline = await Run(Tr, "run_verification", """{"baseline":true}""");
        Assert.True(baseline.Ok, baseline.Text);
        if (operational)
            Assert.True((await _h.Lifecycle.SetTenantStatusAsync("geco-omni", TenantStatus.Operational, LifecycleActor.Ceo)).Ok);
    }

    private async Task<BusToolResult> Run(AgentIdentity who, string tool, string args = "{}") => await _h.Tools.ExecuteAsync(_h.StartSession(who), tool, J(args));

    private async Task<string> OpenAsync(string title = "Aggiunge il filtro")
    {
        var r = await Run(Pm, "open_work_item", $$"""{"titolo":"{{title}}","criteri":["Il filtro riduce la lista"],"sviluppatore":"gecoomni.dev1"}""");
        Assert.True(r.Ok, r.Text);
        return System.Text.RegularExpressions.Regex.Match(r.Text, "wi-[0-9a-f]{8}").Value;
    }

    private void DevBranch(string name, bool breakA = false)
    {
        _repo.Git("checkout", "-q", "-B", name, "main");
        _repo.Write("src/Calc.cs", "riga1\nriga2\nnuova3\nnuova4\n");
        _repo.Write("results.xml", Junit(("A", !breakA), ("B", true)));
        _repo.Write("cobertura.xml", Cobertura);
        _repo.Commit("sviluppo " + name);
        _repo.Git("checkout", "-q", "parcheggio");
    }

    private void AcceptanceBranch(string name, bool ok = true, string tag = "1")
    {
        _repo.Git("checkout", "-q", "-B", name, "main");
        _repo.Write("accept.xml", Junit(("Criterio" + tag, ok)));
        _repo.Commit("accettazione " + name);
        _repo.Git("checkout", "-q", "parcheggio");
    }

    private async Task<BusToolResult> VerifyAsync(string wi, string branch = "feature/x", string? acceptance = "acc/x") =>
        await Run(Tr, "run_verification", $$"""{"work_item":"{{wi}}","ramo":"{{branch}}"{{(acceptance is null ? string.Empty : $",\"ramo_accettazione\":\"{acceptance}\"")}}}""");

    private async Task GiveVerdictsAsync(string wi, bool tech = true, bool security = true, bool acceptance = true)
    {
        if (acceptance)
            Assert.True((await Run(Td, "record_verdict", $$"""{"work_item":"{{wi}}","tipo":"acceptance","esito":"approved","note":"Test scritti dai criteri","ramo":"acc/x"}""")).Ok);
        if (tech)
            Assert.True((await Run(Tl, "record_verdict", $$"""{"work_item":"{{wi}}","tipo":"tech","esito":"approved","note":"Codice chiaro e coerente"}""")).Ok);
        if (security)
            Assert.True((await Run(Sr, "record_verdict", $$"""{"work_item":"{{wi}}","tipo":"security","esito":"approved","note":"Nessun problema trovato"}""")).Ok);
    }

    private async Task<BusToolResult> ApproveAndMergeAsync(string wi)
    {
        var ask = await Run(Pm, "request_approval", $$"""{"tool":"mcp__geco-bus__request_merge","args":{"work_item":"{{wi}}"},"anteprima":"Merge del work item {{wi}} su main","motivazione":"Definition of Done soddisfatta"}""");
        Assert.True(ask.Ok, ask.Text);
        var request = (await _h.Bus.ListOpenRequestsAsync("geco-omni")).Single(r => r.Payload.GetProperty("azione").GetProperty("args").GetProperty("work_item").GetString() == wi);
        Assert.True(await _h.Approvals.DecideAsync(request.CorrelationId!, ApprovalStatus.Approved, "ceo", null, T0));
        await _h.Bus.PublishAsync(new BusMessage(Ids.New("msg"), request.TraceId, Ids.New("spn"), null, request.CorrelationId, "geco-omni", BusAddress.User, BusAddress.Agent("gecoomni.pm"),
            MessageType.ApprovalResult, NotificationPriority.Normal, TrustLevel.Internal, J("""{"esito":"approvato"}"""), null, null, null, T0));
        return await Run(Pm, "request_merge", $$"""{"work_item":"{{wi}}"}""");
    }

    // ───────────── il percorso completo ─────────────

    [Fact]
    public async Task Un_lavoro_percorre_tutta_la_pipeline_e_il_merge_avviene_solo_con_DoD_e_approvazione_del_CEO()
    {
        await SetUpAsync();
        var wi = await OpenAsync();
        DevBranch("feature/x");
        AcceptanceBranch("acc/x");

        var verified = await VerifyAsync(wi);
        Assert.True(verified.Ok, verified.Text);
        Assert.Contains("test verdi", verified.Text, StringComparison.Ordinal);
        Assert.Contains("mancano", verified.Text, StringComparison.Ordinal);            // mancano ancora i verdetti

        var early = await Run(Pm, "prepare_merge", $$"""{"work_item":"{{wi}}"}""");
        Assert.False(early.Ok);
        Assert.Contains("Review del Tech Lead", early.Text, StringComparison.Ordinal);

        await GiveVerdictsAsync(wi);
        var prepared = await Run(Pm, "prepare_merge", $$"""{"work_item":"{{wi}}"}""");
        Assert.True(prepared.Ok, prepared.Text);
        Assert.Contains("src/Calc.cs", prepared.Text, StringComparison.Ordinal);
        Assert.Contains("Verdetto tech: gecoomni.techlead", prepared.Text, StringComparison.Ordinal);

        // senza approvazione il merge non parte, nemmeno con la DoD soddisfatta
        var mainBefore = _repo.Git("rev-parse", "main");
        var noApproval = await Run(Pm, "request_merge", $$"""{"work_item":"{{wi}}"}""");
        Assert.False(noApproval.Ok);
        Assert.Equal(mainBefore, _repo.Git("rev-parse", "main"));

        var merged = await ApproveAndMergeAsync(wi);
        Assert.True(merged.Ok, merged.Text);
        Assert.NotEqual(mainBefore, _repo.Git("rev-parse", "main"));
        Assert.Equal("riga1\nriga2\nnuova3\nnuova4", _repo.Git("show", "main:src/Calc.cs").Replace("\r\n", "\n"));
        Assert.Equal("accept.xml", _repo.Git("ls-tree", "--name-only", "main", "accept.xml")); // anche i test di accettazione sono entrati
        Assert.Equal(WorkItemState.Merged, (await _h.WorkItems.GetAsync("geco-omni", wi))!.State);
        Assert.Contains(await _h.Audit.GetRecentAsync("geco-omni", 100), e => e.Event.Type == "work.merged");

        // l'approvazione era monouso
        Assert.False((await Run(Pm, "request_merge", $$"""{"work_item":"{{wi}}"}""")).Ok);
    }

    [Fact]
    public async Task Una_nuova_modifica_dopo_le_verifiche_e_i_verdetti_li_rende_tutti_obsoleti()
    {
        await SetUpAsync();
        var wi = await OpenAsync();
        DevBranch("feature/x");
        AcceptanceBranch("acc/x");
        await VerifyAsync(wi);
        await GiveVerdictsAsync(wi);
        Assert.True((await Run(Pm, "prepare_merge", $$"""{"work_item":"{{wi}}"}""")).Ok);

        _repo.Git("checkout", "-q", "feature/x");
        _repo.Write("src/Calc.cs", "riga1\nriga2\nnuova3\nnuova4\nfurtiva5\n");
        _repo.Commit("commit dopo le review");
        _repo.Git("checkout", "-q", "parcheggio");

        var again = await Run(Pm, "prepare_merge", $$"""{"work_item":"{{wi}}"}""");
        Assert.False(again.Ok);
        Assert.Contains("cambiato dopo l'ultima verifica", again.Text, StringComparison.Ordinal);
        var ask = await Run(Pm, "request_approval", $$"""{"tool":"mcp__geco-bus__request_merge","args":{"work_item":"{{wi}}"},"anteprima":"Merge","motivazione":"Richiesto dal CEO"}""");
        Assert.False(ask.Ok);                                                               // al CEO non si chiede un merge che il codice rifiuterebbe
        Assert.Empty(await _h.Bus.ListOpenRequestsAsync("geco-omni"));
    }

    [Fact]
    public async Task Una_regressione_rispetto_alla_baseline_blocca_la_DoD()
    {
        await SetUpAsync();
        var wi = await OpenAsync();
        DevBranch("feature/x", breakA: true);
        AcceptanceBranch("acc/x");

        var verified = await VerifyAsync(wi);

        Assert.True(verified.Ok, verified.Text);
        Assert.Contains("1 rossi", verified.Text, StringComparison.Ordinal);
        await GiveVerdictsAsync(wi);
        var prepared = await Run(Pm, "prepare_merge", $$"""{"work_item":"{{wi}}"}""");
        Assert.False(prepared.Ok);
        Assert.Contains("Nuovi fallimenti: S.A", prepared.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Un_test_di_accettazione_rosso_blocca_anche_se_tutti_i_ruoli_approvano()
    {
        await SetUpAsync();
        var wi = await OpenAsync();
        DevBranch("feature/x");
        AcceptanceBranch("acc/x", ok: false);
        await VerifyAsync(wi);
        await GiveVerdictsAsync(wi);

        var prepared = await Run(Pm, "prepare_merge", $$"""{"work_item":"{{wi}}"}""");

        Assert.False(prepared.Ok);
        Assert.Contains("Test di accettazione", prepared.Text, StringComparison.Ordinal);
    }

    // ───────────── separazione dei ruoli e gate ─────────────

    [Theory]
    [InlineData("gecoomni.pm", "tech")]
    [InlineData("gecoomni.dev1", "tech")]
    [InlineData("gecoomni.dev1", "security")]
    [InlineData("gecoomni.techlead", "security")]
    [InlineData("gecoomni.security", "tech")]
    [InlineData("gecoomni.testdesigner", "context")]
    [InlineData("gecoomni.knowledge", "acceptance")]
    [InlineData("gecoomni.pm", "acceptance")]
    public async Task Un_verdetto_lo_puo_dare_solo_il_ruolo_designato_e_il_tentativo_e_nell_audit(string agent, string kind)
    {
        await SetUpAsync();
        var wi = await OpenAsync();
        DevBranch("feature/x");
        AcceptanceBranch("acc/x");
        await VerifyAsync(wi);

        var result = await Run(new AgentIdentity(agent, "geco-omni"), "record_verdict", $$"""{"work_item":"{{wi}}","tipo":"{{kind}}","esito":"approved","note":"Va bene così","ramo":"acc/x"}""");

        Assert.False(result.Ok, $"{agent} non doveva poter dare «{kind}»");
        Assert.Empty(await _h.WorkItems.VerdictsAsync("geco-omni", wi));
    }

    [Theory]
    [InlineData("gecoomni.dev1")]
    [InlineData("gecoomni.pm")]
    [InlineData("gecoomni.techlead")]
    public async Task Le_verifiche_le_chiede_solo_il_Test_Runner_e_non_un_agente_che_dichiara_di_averle_fatte(string agent)
    {
        await SetUpAsync();
        var wi = await OpenAsync();
        DevBranch("feature/x");

        var result = await Run(new AgentIdentity(agent, "geco-omni"), "run_verification", $$"""{"work_item":"{{wi}}","ramo":"feature/x"}""");

        Assert.False(result.Ok);
        Assert.Null(await _h.WorkItems.LatestVerificationAsync("geco-omni", wi));
    }

    [Theory]
    [InlineData("gecoomni.dev1")]
    [InlineData("gecoomni.techlead")]
    [InlineData("gecoomni.testrunner")]
    public async Task Solo_il_PM_apre_work_item_prepara_e_chiede_il_merge(string agent)
    {
        await SetUpAsync();
        var who = new AgentIdentity(agent, "geco-omni");

        Assert.False((await Run(who, "open_work_item", """{"titolo":"Qualcosa di nuovo","criteri":["Funziona bene"],"sviluppatore":"gecoomni.dev1"}""")).Ok);
        Assert.False((await Run(who, "prepare_merge", """{"work_item":"wi-00000000"}""")).Ok);
        Assert.False((await Run(who, "request_merge", """{"work_item":"wi-00000000"}""")).Ok);
    }

    [Fact]
    public async Task L_approvazione_del_merge_di_un_work_item_non_vale_per_un_altro()
    {
        await SetUpAsync();
        var first = await OpenAsync("Primo lavoro");
        var second = await OpenAsync("Secondo lavoro");
        DevBranch("feature/x");
        AcceptanceBranch("acc/x");
        await VerifyAsync(first);
        await GiveVerdictsAsync(first);
        Assert.True((await Run(Pm, "request_approval", $$"""{"tool":"mcp__geco-bus__request_merge","args":{"work_item":"{{first}}"},"anteprima":"Merge del primo","motivazione":"Richiesto dal CEO"}""")).Ok);
        await _h.Approvals.DecideAsync(Assert.Single(await _h.Bus.ListOpenRequestsAsync("geco-omni")).CorrelationId!, ApprovalStatus.Approved, "ceo", null, T0);

        var other = await Run(Pm, "request_merge", $$"""{"work_item":"{{second}}"}""");

        Assert.False(other.Ok);
        Assert.Equal(WorkItemState.Open, (await _h.WorkItems.GetAsync("geco-omni", second))!.State);
    }

    [Fact]
    public async Task Un_reparto_non_operativo_non_accetta_work_item_e_uno_appena_creato_non_riceve_nemmeno_task()
    {
        await SetUpAsync(operational: false);

        var open = await Run(Pm, "open_work_item", """{"titolo":"Troppo presto","criteri":["Funziona bene"],"sviluppatore":"gecoomni.dev1"}""");
        Assert.False(open.Ok);
        Assert.Contains("non è operativo", open.Text, StringComparison.Ordinal);

        // un reparto appena creato (non ancora in onboarding) rifiuta anche i task dal bus
        var fresh = new DepartmentParameters("geco-nuovo", "Nuovo", TenantKind.Internal, TenantIsolation.None, "C#", new RepositoryDefinition("r", _repo.Path, "main"), "", 1, 1_000_000, 0);
        Assert.True((await _h.Lifecycle.CreateDepartmentAsync(fresh, LifecycleActor.Ceo)).Ok);
        var task = new BusMessage("m1", "t1", "s1", null, "c1", "geco-nuovo", BusAddress.User, BusAddress.Agent("geconuovo.pm"), MessageType.Task, NotificationPriority.Normal, TrustLevel.Internal,
            J("""{"testo":"fai qualcosa"}"""), null, null, null, T0);
        var published = await _h.Bus.PublishAsync(task);
        Assert.False(published.Accepted);
        Assert.Contains("onboarding", published.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task I_work_item_di_un_reparto_non_si_vedono_ne_si_toccano_da_un_altro_tenant()
    {
        await SetUpAsync();
        var wi = await OpenAsync();

        var personal = _h.StartSession(Cal); // un agente del tenant personale
        var list = await _h.Tools.ExecuteAsync(personal, "list_work_items", J("{}"));
        Assert.False(list.Ok);                                                           // il tenant personale non ha un reparto
        Assert.Null(await _h.WorkItems.GetAsync("personale", wi));                       // e il work item non esiste nel suo spazio
        Assert.NotNull(await _h.WorkItems.GetAsync("geco-omni", wi));
    }

    [Fact]
    public async Task Il_Test_Runner_non_puo_verificare_il_ramo_base_come_se_fosse_lavoro_e_un_ramo_senza_modifiche_e_rifiutato()
    {
        await SetUpAsync();
        var wi = await OpenAsync();
        _repo.Git("branch", "vuoto", "main");

        Assert.False((await VerifyAsync(wi, "main", null)).Ok);
        var empty = await VerifyAsync(wi, "vuoto", null);
        Assert.False(empty.Ok);
        Assert.Contains("nessuna modifica", empty.Text.ToLowerInvariant().Replace("non ha modifiche", "nessuna modifica"), StringComparison.Ordinal);
    }

    // ───────────── metriche della beta (doc 12 §9) sul percorso reale ─────────────

    [Fact]
    public async Task Dieci_lavori_in_sequenza_superano_la_DoD_e_arrivano_al_merge_con_un_solo_intervento_del_CEO_ciascuno()
    {
        await SetUpAsync();
        var merged = 0;
        for (var i = 1; i <= 10; i++)
        {
            var wi = await OpenAsync($"Lavoro numero {i}");
            _repo.Git("checkout", "-q", "-B", "feature/x", "main");
            _repo.Write($"src/Calc{i}.cs", "riga1\nriga2\nnuova3\nnuova4\n");
            _repo.Write("src/Calc.cs", "riga1\nriga2\nnuova3\nnuova4\n");
            _repo.Write("results.xml", Junit(("A", true), ("B", true)));
            _repo.Write("cobertura.xml", Cobertura.Replace("src/Calc.cs", $"src/Calc{i}.cs", StringComparison.Ordinal));
            _repo.Commit($"sviluppo {i}");
            _repo.Git("checkout", "-q", "parcheggio");
            AcceptanceBranch("acc/x", tag: i.ToString());

            Assert.True((await VerifyAsync(wi)).Ok);
            await GiveVerdictsAsync(wi);
            var prepared = await Run(Pm, "prepare_merge", $$"""{"work_item":"{{wi}}"}""");
            Assert.True(prepared.Ok, $"lavoro {i}: {prepared.Text}");
            if ((await ApproveAndMergeAsync(wi)).Ok)
                merged++;
        }

        Assert.Equal(10, merged);
        Assert.Equal(10, (await _h.WorkItems.ListAsync("geco-omni")).Count(x => x.State == WorkItemState.Merged));
    }
}
