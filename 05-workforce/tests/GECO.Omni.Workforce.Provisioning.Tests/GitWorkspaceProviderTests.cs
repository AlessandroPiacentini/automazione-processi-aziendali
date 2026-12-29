using System.Diagnostics;
using GECO.Omni.Workforce.Provisioning;
using Xunit;

namespace GECO.Omni.Workforce.Provisioning.Tests;

/// <summary>Il provider dei worktree con git vero su un repository temporaneo (ADR-013).</summary>
public sealed class GitWorkspaceProviderTests : IDisposable
{
    private static readonly AgentIdentity Dev = new("ops.dev", "personale");

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wf-git-" + Guid.NewGuid().ToString("N"));
    private readonly string _repo;
    private readonly string _agentDir;
    private readonly GitWorkspaceProvider _provider;

    public GitWorkspaceProviderTests()
    {
        _repo = Path.Combine(_dir, "repo");
        _agentDir = Path.Combine(_dir, "agent");
        Directory.CreateDirectory(_repo);
        Directory.CreateDirectory(_agentDir);
        Git(_repo, "init", "-q", "-b", "main");
        File.WriteAllText(Path.Combine(_repo, "README.md"), "uno\n");
        File.WriteAllText(Path.Combine(_repo, "App.cs"), "class App {}\n");
        Git(_repo, "add", ".");
        Git(_repo, "commit", "-q", "-m", "iniziale");
        _provider = new GitWorkspaceProvider(new Dictionary<string, string> { ["sandbox"] = _repo });
    }

    public void Dispose()
    {
        try
        {
            foreach (var f in Directory.EnumerateFiles(_dir, "*", SearchOption.AllDirectories))
                File.SetAttributes(f, FileAttributes.Normal); // i file di .git sono di sola lettura su Windows
            Directory.Delete(_dir, true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static string Git(string cwd, params string[] args)
    {
        var info = new ProcessStartInfo("git") { WorkingDirectory = cwd, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        info.ArgumentList.Add("-c");
        info.ArgumentList.Add("user.name=Test");
        info.ArgumentList.Add("-c");
        info.ArgumentList.Add("user.email=test@example.com");
        foreach (var a in args) info.ArgumentList.Add(a);
        using var p = Process.Start(info)!;
        var output = p.StandardOutput.ReadToEnd();
        var error = p.StandardError.ReadToEnd();
        p.WaitForExit();
        Assert.True(p.ExitCode == 0, $"git {string.Join(' ', args)}: {error}");
        return output;
    }

    [Fact]
    public async Task Ogni_task_ha_il_suo_worktree_su_un_ramo_dedicato_fuori_dal_repository_principale()
    {
        var a = await _provider.PrepareAsync(Dev, _agentDir, "sandbox", "HEAD", "thread-a");
        var b = await _provider.PrepareAsync(Dev, _agentDir, "sandbox", "HEAD", "thread-b");

        Assert.NotEqual(a.Path, b.Path);
        Assert.StartsWith(Path.Combine(_agentDir, "workspace"), a.Path, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith("workforce/ops.dev/", a.Branch, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(a.Path, "App.cs")));
        Assert.Equal("main", Git(_repo, "rev-parse", "--abbrev-ref", "HEAD").Trim()); // il repository principale non si è mosso
        Assert.Equal(a.Branch, Git(a.Path, "rev-parse", "--abbrev-ref", "HEAD").Trim());
    }

    [Fact]
    public async Task Lo_stesso_thread_riprende_lo_stesso_worktree_con_le_modifiche()
    {
        var first = await _provider.PrepareAsync(Dev, _agentDir, "sandbox", "HEAD", "thread-a");
        File.WriteAllText(Path.Combine(first.Path, "App.cs"), "class App { int X; }\n");

        var again = await _provider.PrepareAsync(Dev, _agentDir, "sandbox", "HEAD", "thread-a");

        Assert.Equal(first.Path, again.Path);
        Assert.Equal(first.BaseCommit, again.BaseCommit);
        Assert.Contains("int X", File.ReadAllText(Path.Combine(again.Path, "App.cs")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Il_report_mostra_commit_file_non_committati_e_file_nuovi_senza_toccare_nulla()
    {
        var w = await _provider.PrepareAsync(Dev, _agentDir, "sandbox", "HEAD", "thread-a");
        Assert.False((await _provider.DescribeChangesAsync(w)).HasChanges);

        File.WriteAllText(Path.Combine(w.Path, "App.cs"), "class App { int X; }\n");
        Git(w.Path, "commit", "-q", "-am", "aggiunge X");
        File.WriteAllText(Path.Combine(w.Path, "Nuovo.cs"), "class Nuovo {}\n");

        var changes = await _provider.DescribeChangesAsync(w);

        Assert.True(changes.HasChanges);
        Assert.Contains("aggiunge X", changes.Summary, StringComparison.Ordinal);
        Assert.Contains("Nuovo.cs", changes.Summary, StringComparison.Ordinal);
        Assert.Contains("+class App { int X; }", changes.Diff, StringComparison.Ordinal);
        Assert.Equal("main", Git(_repo, "rev-parse", "--abbrev-ref", "HEAD").Trim());
        Assert.Equal(string.Empty, Git(_repo, "status", "--porcelain").Trim()); // il repository principale è intatto
    }

    [Fact]
    public async Task Un_diff_enorme_viene_troncato()
    {
        var w = await _provider.PrepareAsync(Dev, _agentDir, "sandbox", "HEAD", "thread-a");
        File.WriteAllText(Path.Combine(w.Path, "README.md"), string.Join("\n", Enumerable.Range(0, 5000).Select(i => "riga " + i)));
        var changes = await _provider.DescribeChangesAsync(w);
        Assert.True(changes.Truncated);
        Assert.True(changes.Diff.Length <= 6000);
    }

    [Theory]
    [InlineData("sconosciuto", "HEAD")]       // un repository che non è nella configurazione del nodo
    [InlineData("sandbox", "--upload-pack=x")] // un riferimento che sembra un'opzione
    [InlineData("sandbox", "main..HEAD")]
    [InlineData("sandbox", "ramo che non esiste")]
    public async Task Repository_o_riferimenti_non_validi_non_creano_nessun_worktree(string repo, string baseRef)
    {
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await _provider.PrepareAsync(Dev, _agentDir, repo, baseRef, "t"));
        Assert.False(Directory.Exists(Path.Combine(_agentDir, "workspace")) && Directory.GetDirectories(Path.Combine(_agentDir, "workspace")).Length > 0);
    }

    [Fact]
    public async Task Un_percorso_che_non_e_un_repository_git_e_rifiutato()
    {
        var notRepo = Path.Combine(_dir, "vuota");
        Directory.CreateDirectory(notRepo);
        var provider = new GitWorkspaceProvider(new Dictionary<string, string> { ["x"] = notRepo });
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await provider.PrepareAsync(Dev, _agentDir, "x", "HEAD", "t"));
    }
}
