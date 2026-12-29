using GECO.Omni.Workforce.Domain;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace GECO.Omni.Workforce.Provisioning;

/// <summary>
/// <see cref="IWorkspaceProvider"/> su <c>git worktree</c> (ADR-013). Ogni thread di task ha il suo worktree sul ramo <c>workforce/&lt;agente&gt;/&lt;chiave&gt;</c>,
/// dentro la cartella dell'agente. I repository sono nomi logici della configurazione del nodo: l'agente non sceglie mai un percorso. Git si invoca solo con
/// argomenti separati (nessuna shell, nessuna stringa di comando), senza prompt interattivi e con un timeout.
/// </summary>
public sealed class GitWorkspaceProvider : IWorkspaceProvider
{
    private const int MaxDiffChars = 6000;
    private static readonly TimeSpan GitTimeout = TimeSpan.FromSeconds(60);

    private readonly IReadOnlyDictionary<string, string> _repositories;
    private readonly string _gitPath;

    /// <summary>Crea il provider con i repository noti (nome logico → percorso).</summary>
    public GitWorkspaceProvider(IReadOnlyDictionary<string, string> repositories, string gitPath = "git")
    {
        _repositories = repositories ?? throw new ArgumentNullException(nameof(repositories));
        _gitPath = gitPath;
    }

    /// <inheritdoc />
    public async ValueTask<WorkspaceLease> PrepareAsync(AgentIdentity agent, string agentDirectory, string repoName, string baseRef, string thread, CancellationToken ct = default, string? nodeId = null)
    {
        ArgumentNullException.ThrowIfNull(agent);
        if (!_repositories.TryGetValue(repoName, out var repo))
            throw new InvalidOperationException($"Il repository '{repoName}' non è configurato su questo nodo.");
        if (baseRef.StartsWith('-') || baseRef.Contains("..", StringComparison.Ordinal) || baseRef.Any(char.IsWhiteSpace))
            throw new InvalidOperationException($"Riferimento git non valido: '{baseRef}'.");
        if (!Directory.Exists(repo))
            throw new InvalidOperationException($"Il repository '{repoName}' non esiste in {repo}.");
        await RunAsync(repo, ["rev-parse", "--show-toplevel"], ct).ConfigureAwait(false); // non è un repository git: lancia

        var key = "t" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(thread)))[..10];
        var branch = $"workforce/{agent.AgentId}/{key}";
        var path = Path.Combine(agentDirectory, "workspace", key);

        if (Directory.Exists(path) && File.Exists(Path.Combine(path, ".git")))
        {
            var known = (await TryRunAsync(repo, ["config", "--get", $"branch.{branch}.workforcebase"], ct).ConfigureAwait(false)).Trim();
            if (known.Length > 0)
                return new WorkspaceLease(WorkspacePaths.Canonicalize(path) ?? path, branch, known);
        }

        var baseCommit = (await RunAsync(repo, ["rev-parse", "--verify", baseRef + "^{commit}"], ct).ConfigureAwait(false)).Trim();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var branchExists = (await TryRunAsync(repo, ["rev-parse", "--verify", "--quiet", "refs/heads/" + branch], ct).ConfigureAwait(false)).Trim().Length > 0;
        if (branchExists)
            await RunAsync(repo, ["worktree", "add", path, branch], ct).ConfigureAwait(false);
        else
            await RunAsync(repo, ["worktree", "add", "-b", branch, path, baseCommit], ct).ConfigureAwait(false);
        await RunAsync(repo, ["config", $"branch.{branch}.workforcebase", baseCommit], ct).ConfigureAwait(false);
        return new WorkspaceLease(WorkspacePaths.Canonicalize(path) ?? path, branch, baseCommit);
    }

    /// <inheritdoc />
    public async ValueTask<WorkspaceChanges> DescribeChangesAsync(WorkspaceLease lease, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(lease);
        var status = (await RunAsync(lease.Path, ["status", "--porcelain"], ct).ConfigureAwait(false)).TrimEnd();
        var stat = (await RunAsync(lease.Path, ["diff", "--stat", lease.BaseCommit], ct).ConfigureAwait(false)).TrimEnd();
        var diff = await RunAsync(lease.Path, ["diff", lease.BaseCommit], ct).ConfigureAwait(false);
        var commits = (await RunAsync(lease.Path, ["log", "--oneline", $"{lease.BaseCommit}..HEAD"], ct).ConfigureAwait(false)).TrimEnd();

        var summary = new StringBuilder();
        if (commits.Length > 0)
            summary.AppendLine("Commit:").AppendLine(commits);
        if (status.Length > 0)
            summary.AppendLine("Non ancora committato:").AppendLine(status);
        if (stat.Length > 0)
            summary.AppendLine(stat);
        var truncated = diff.Length > MaxDiffChars;
        return new WorkspaceChanges(commits.Length > 0 || status.Length > 0 || stat.Length > 0, summary.ToString().TrimEnd(), truncated ? diff[..MaxDiffChars] : diff, truncated);
    }

    private async Task<string> TryRunAsync(string cwd, IReadOnlyList<string> args, CancellationToken ct)
    {
        try { return await RunAsync(cwd, args, ct).ConfigureAwait(false); }
        catch (InvalidOperationException) { return string.Empty; }
    }

    private async Task<string> RunAsync(string cwd, IReadOnlyList<string> args, CancellationToken ct)
    {
        var info = new ProcessStartInfo(_gitPath)
        {
            WorkingDirectory = cwd,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        foreach (var a in args)
            info.ArgumentList.Add(a);
        info.Environment["GIT_TERMINAL_PROMPT"] = "0";
        info.Environment["GIT_OPTIONAL_LOCKS"] = "0";

        using var process = Process.Start(info) ?? throw new InvalidOperationException("git non si è avviato.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(GitTimeout);
        var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            var output = await stdout.ConfigureAwait(false);
            var error = await stderr.ConfigureAwait(false);
            if (process.ExitCode != 0)
                throw new InvalidOperationException($"git {args[0]} è fallito ({process.ExitCode}): {Trim(error)}");
            return output;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            process.Kill(true);
            throw new InvalidOperationException($"git {args[0]} ha superato il tempo massimo.");
        }
    }

    private static string Trim(string s) => s.Length <= 300 ? s.Trim() : s[..300].Trim();
}
