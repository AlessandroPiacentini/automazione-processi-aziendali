using System.Diagnostics;
using GECO.Omni.Workforce.Orchestration;
using GECO.Omni.Workforce.Registry;
using Xunit;

namespace GECO.Omni.Workforce.Orchestration.Tests;

/// <summary>Un repository git vero in una cartella temporanea.</summary>
internal sealed class TestRepo : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "wf-repo-" + Guid.NewGuid().ToString("N"));

    public TestRepo()
    {
        Directory.CreateDirectory(Path);
        Git("init", "-q", "-b", "main");
        Git("config", "user.name", "Test");
        Git("config", "user.email", "test@localhost");
        Git("config", "commit.gpgsign", "false");
    }

    public string Git(params string[] args)
    {
        var info = new ProcessStartInfo("git") { WorkingDirectory = Path, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in args)
            info.ArgumentList.Add(a);
        using var p = Process.Start(info)!;
        var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0)
            throw new InvalidOperationException($"git {string.Join(' ', args)}: {output}");
        return output.Trim();
    }

    public void Write(string relative, string content)
    {
        var file = System.IO.Path.Combine(Path, relative);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
        File.WriteAllText(file, content);
    }

    public string Commit(string message)
    {
        Git("add", "-A");
        Git("commit", "-q", "-m", message);
        return Git("rev-parse", "HEAD");
    }

    public void Dispose()
    {
        try
        {
            foreach (var f in Directory.EnumerateFileSystemEntries(Path, "*", SearchOption.AllDirectories))
                File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(Path, true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

public sealed class GitOpsTests : IDisposable
{
    private readonly TestRepo _repo = new();
    private readonly GitCli _git = new();

    public void Dispose() => _repo.Dispose();

    private void Seed()
    {
        _repo.Write("a.txt", "uno\n");
        _repo.Commit("base");
        _repo.Git("checkout", "-q", "-b", "feature/x");
        _repo.Write("b.txt", "due\n");
        _repo.Commit("feature");
        _repo.Git("checkout", "-q", "-b", "elsewhere"); // così main non è in uso in nessuna cartella di lavoro
    }

    [Fact]
    public async Task Head_diff_e_stat_di_un_ramo()
    {
        Seed();

        Assert.NotNull(await _git.HeadAsync(_repo.Path, "feature/x"));
        Assert.Null(await _git.HeadAsync(_repo.Path, "non-esiste"));
        var diff = await _git.DiffAsync(_repo.Path, "main", "feature/x");
        Assert.Contains("+++ b/b.txt", diff, StringComparison.Ordinal);
        Assert.Contains("+due", diff, StringComparison.Ordinal);
        Assert.Contains("b.txt", await _git.DiffStatAsync(_repo.Path, "main", "feature/x"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Il_merge_aggiorna_il_ramo_base_senza_toccare_le_cartelle_di_lavoro()
    {
        Seed();
        var before = _repo.Git("rev-parse", "main");

        var result = await _git.MergeAsync(_repo.Path, "main", ["feature/x"], "Merge wi-1", "workforce/merge-wi-1");

        Assert.True(result.Ok, result.Message);
        Assert.NotEqual(before, _repo.Git("rev-parse", "main"));
        Assert.Equal(result.Commit, _repo.Git("rev-parse", "main"));
        Assert.Contains("Merge wi-1", _repo.Git("log", "-1", "--format=%s", "main"), StringComparison.Ordinal);
        Assert.Equal(2, _repo.Git("log", "-1", "--format=%P", "main").Split(' ').Length); // commit di merge vero (--no-ff)
        Assert.Equal(string.Empty, _repo.Git("status", "--porcelain"));                    // la cartella di lavoro è intatta
        Assert.DoesNotContain("wf-merge-", _repo.Git("worktree", "list"), StringComparison.Ordinal); // il worktree temporaneo è stato tolto
    }

    [Fact]
    public async Task Se_il_ramo_base_e_aperto_in_una_cartella_il_merge_resta_su_un_ramo_di_appoggio_e_main_non_si_muove()
    {
        Seed();
        _repo.Git("checkout", "-q", "main");
        var before = _repo.Git("rev-parse", "main");

        var result = await _git.MergeAsync(_repo.Path, "main", ["feature/x"], "Merge wi-2", "workforce/merge-wi-2");

        Assert.False(result.Ok);
        Assert.Contains("workforce/merge-wi-2", result.Message, StringComparison.Ordinal);
        Assert.Equal(before, _repo.Git("rev-parse", "main"));
        Assert.Equal(result.Commit, _repo.Git("rev-parse", "workforce/merge-wi-2"));
    }

    [Fact]
    public async Task Un_conflitto_non_cambia_nulla_e_non_lascia_cartelle_temporanee()
    {
        Seed();
        _repo.Git("checkout", "-q", "main");
        _repo.Write("b.txt", "diverso\n");
        _repo.Commit("conflitto su main");
        _repo.Git("checkout", "-q", "elsewhere");
        var before = _repo.Git("rev-parse", "main");

        var result = await _git.MergeAsync(_repo.Path, "main", ["feature/x"], "Merge wi-3", "workforce/merge-wi-3");

        Assert.False(result.Ok);
        Assert.Contains("conflitti", result.Message, StringComparison.Ordinal);
        Assert.Equal(before, _repo.Git("rev-parse", "main"));
        Assert.Single(_repo.Git("worktree", "list").Split('\n'));
    }

    [Fact]
    public async Task Un_ramo_inesistente_e_rifiutato_prima_di_toccare_qualcosa()
    {
        Seed();

        var result = await _git.MergeAsync(_repo.Path, "main", ["fantasma"], "m", "workforce/merge-x");

        Assert.False(result.Ok);
        Assert.Contains("non esiste", result.Message, StringComparison.Ordinal);
    }
}

public sealed class VerificationRunnerTests : IDisposable
{
    private readonly TestRepo _repo = new();
    private readonly ProcessVerificationRunner _runner = new();
    private static readonly bool Windows = OperatingSystem.IsWindows();

    public void Dispose() => _repo.Dispose();

    private static string Junit(params (string Name, bool Ok)[] tests) =>
        "<testsuite>" + string.Concat(tests.Select(t => t.Ok ? $"<testcase classname=\"S\" name=\"{t.Name}\"/>" : $"<testcase classname=\"S\" name=\"{t.Name}\"><failure>no</failure></testcase>")) + "</testsuite>";

    private RepositoryDefinition Definition(string? build = "git --version", string? test = null, string? accept = null, string? coverage = null) =>
        new("omni", _repo.Path, "main", build, test ?? CopyCommand("results.xml"), accept ?? CopyCommand("accept.xml"), coverage ?? CopyCommand("cobertura.xml"));

    private static string CopyCommand(string file) => Windows ? $"copy {file} \"{{results}}\\{file}\" >nul" : $"cp {file} \"{{results}}/{file}\"";

    private VerificationRequest Request(string branch, string? acceptance = null, bool coverage = false, RepositoryDefinition? def = null, TimeSpan? timeout = null) =>
        new(def ?? Definition(), branch, acceptance, timeout ?? TimeSpan.FromSeconds(60), coverage);

    private void Base()
    {
        _repo.Write("results.xml", Junit(("A", true), ("B", true)));
        _repo.Write("src/Calc.cs", "riga1\nriga2\n");
        _repo.Commit("base");
    }

    [Fact]
    public async Task Esegue_build_e_test_in_una_copia_e_legge_gli_esiti_dai_file()
    {
        Base();
        _repo.Git("checkout", "-q", "-b", "feature/x");
        _repo.Write("results.xml", Junit(("A", true), ("B", false)));
        var head = _repo.Commit("rompe B");
        _repo.Git("checkout", "-q", "main");

        var report = await _runner.RunAsync(Request("feature/x"));

        Assert.Equal(head, report.Sha);
        Assert.True(report.BuildOk);
        Assert.Contains(report.Tests, t => t is { Name: "S.B", Outcome: "failed" });
        Assert.Contains(report.Tests, t => t is { Name: "S.A", Outcome: "passed" });
        Assert.Null(report.AcceptanceOk);                                       // senza ramo di accettazione non si dichiara nulla
        Assert.Single(_repo.Git("worktree", "list").Split('\n'));      // la copia di lavoro è stata tolta
    }

    [Fact]
    public async Task Una_build_rossa_ferma_tutto_e_riporta_la_coda_dell_output()
    {
        Base();
        _repo.Git("branch", "feature/x");
        var def = Definition(build: Windows ? "echo errore-di-compilazione & exit 1" : "echo errore-di-compilazione; exit 1");

        var report = await _runner.RunAsync(Request("feature/x", def: def));

        Assert.False(report.BuildOk);
        Assert.Empty(report.Tests); // niente test su una build rossa
        Assert.Contains("errore-di-compilazione", report.LogTail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Un_comando_di_test_che_fallisce_senza_risultati_non_passa_in_silenzio()
    {
        Base();
        _repo.Git("branch", "feature/x");
        var def = Definition(test: Windows ? "exit 3" : "exit 3");

        var report = await _runner.RunAsync(Request("feature/x", def: def));

        Assert.Contains(report.Tests, t => t.Outcome == "failed");
    }

    [Fact]
    public async Task I_test_di_accettazione_si_uniscono_al_ramo_prima_di_eseguirli_e_il_loro_commit_e_registrato()
    {
        Base();
        _repo.Git("checkout", "-q", "-b", "acc/x");
        _repo.Write("accept.xml", Junit(("Criterio1", true)));
        var accSha = _repo.Commit("test di accettazione");
        _repo.Git("checkout", "-q", "main");
        _repo.Git("checkout", "-q", "-b", "feature/x");
        _repo.Write("src/Calc.cs", "riga1\nriga2\nriga3\n");
        _repo.Commit("sviluppo");
        _repo.Git("checkout", "-q", "main");

        var report = await _runner.RunAsync(Request("feature/x", "acc/x"));

        Assert.Equal(accSha, report.AcceptanceSha);
        Assert.True(report.AcceptanceOk);
    }

    [Fact]
    public async Task Un_test_di_accettazione_rosso_o_un_conflitto_con_il_ramo_non_sono_verdi()
    {
        Base();
        _repo.Git("checkout", "-q", "-b", "acc/x");
        _repo.Write("accept.xml", Junit(("Criterio1", false)));
        _repo.Commit("accettazione rossa");
        _repo.Git("checkout", "-q", "main");
        _repo.Git("checkout", "-q", "-b", "feature/x");
        _repo.Write("src/Calc.cs", "x\n");
        _repo.Commit("sviluppo");
        _repo.Git("checkout", "-q", "main");

        Assert.False((await _runner.RunAsync(Request("feature/x", "acc/x"))).AcceptanceOk);

        _repo.Git("checkout", "-q", "acc/x");
        _repo.Write("src/Calc.cs", "y\n");
        _repo.Commit("tocca lo stesso file");
        _repo.Git("checkout", "-q", "main");
        var conflict = await _runner.RunAsync(Request("feature/x", "acc/x"));
        Assert.False(conflict.AcceptanceOk);
        Assert.False(conflict.BuildOk);
        Assert.Contains("conflitto", conflict.LogTail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task La_copertura_conta_solo_le_righe_modificate()
    {
        Base();
        _repo.Git("checkout", "-q", "-b", "feature/x");
        _repo.Write("src/Calc.cs", "riga1\nriga2\nnuova3\nnuova4\n"); // righe 3 e 4 nuove
        _repo.Write("cobertura.xml", "<coverage><packages><package><classes><class filename=\"src/Calc.cs\"><lines><line number=\"1\" hits=\"0\"/><line number=\"3\" hits=\"1\"/><line number=\"4\" hits=\"0\"/></lines></class></classes></package></packages></coverage>");
        _repo.Commit("sviluppo");
        _repo.Git("checkout", "-q", "main");

        var report = await _runner.RunAsync(Request("feature/x", coverage: true));

        Assert.Equal(50.0, report.CoveragePercent); // 1 riga coperta su 2 modificate (la riga 1 non conta)
    }

    [Fact]
    public async Task Un_comando_troppo_lento_viene_interrotto()
    {
        Base();
        _repo.Git("branch", "feature/x");
        var def = Definition(build: Windows ? "ping -n 30 127.0.0.1 >nul" : "sleep 30");

        var report = await _runner.RunAsync(Request("feature/x", def: def, timeout: TimeSpan.FromSeconds(2)));

        Assert.False(report.BuildOk);
        Assert.Contains("interrotto", report.LogTail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Le_variabili_che_sembrano_segreti_non_arrivano_ai_comandi()
    {
        Base();
        _repo.Git("branch", "feature/x");
        Environment.SetEnvironmentVariable("WF_TEST_API_KEY", "segretissimo");
        try
        {
            var def = Definition(build: Windows ? "if defined WF_TEST_API_KEY (exit 1) else (exit 0)" : "test -z \"$WF_TEST_API_KEY\"");

            var report = await _runner.RunAsync(Request("feature/x", def: def));

            Assert.True(report.BuildOk);
        }
        finally { Environment.SetEnvironmentVariable("WF_TEST_API_KEY", null); }
    }

    [Fact]
    public void Il_parser_legge_TRX_e_JUnit_e_ignora_xml_con_DTD()
    {
        var trx = System.Xml.Linq.XDocument.Parse("<TestRun xmlns=\"http://microsoft.com/schemas/VisualStudio/TeamTest/2010\"><Results><UnitTestResult testName=\"N1\" outcome=\"Passed\"/><UnitTestResult testName=\"N2\" outcome=\"Failed\"/><UnitTestResult testName=\"N3\" outcome=\"NotExecuted\"/></Results></TestRun>");

        var results = TestResultParser.Parse(trx).ToList();

        Assert.Equal(["passed", "failed", "skipped"], results.Select(r => r.Outcome));
        var dir = Path.Combine(Path.GetTempPath(), "wf-xml-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "evil.xml"), "<!DOCTYPE x [<!ENTITY e SYSTEM \"file:///etc/passwd\">]><testsuite><testcase name=\"&e;\"/></testsuite>");
        Assert.Empty(TestResultParser.ParseDirectory(dir));
        Directory.Delete(dir, true);
    }
}
