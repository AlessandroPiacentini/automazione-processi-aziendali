using System.Diagnostics;
using System.Text;

namespace GECO.Omni.Workforce.Orchestration;

/// <summary>Il risultato di un merge fatto dal codice.</summary>
/// <param name="Ok">Il ramo base è stato aggiornato.</param>
/// <param name="Commit">Il commit risultante (anche se il ramo base non è stato aggiornato).</param>
/// <param name="Message">Cosa è successo, per il CEO.</param>
public sealed record MergeOutcome(bool Ok, string? Commit, string Message);

/// <summary>Le operazioni git di cui il reparto ha bisogno, tutte eseguite dal control plane (mai da un agente).</summary>
public interface IGitOps
{
    /// <summary>Il commit di un ramo, o null se non esiste.</summary>
    /// <param name="repositoryPath">Il repository.</param>
    /// <param name="branch">Il ramo.</param>
    /// <param name="ct">Annullamento.</param>
    Task<string?> HeadAsync(string repositoryPath, string branch, CancellationToken ct = default);

    /// <summary>Il diff senza contesto (<c>-U0</c>) fra il punto di incontro con il ramo base e il ramo, limitato a una dimensione ragionevole.</summary>
    /// <param name="repositoryPath">Il repository.</param>
    /// <param name="baseBranch">Il ramo base.</param>
    /// <param name="branch">Il ramo.</param>
    /// <param name="ct">Annullamento.</param>
    Task<string> DiffAsync(string repositoryPath, string baseBranch, string branch, CancellationToken ct = default);

    /// <summary>Il riepilogo dei file toccati (<c>--stat</c>).</summary>
    /// <param name="repositoryPath">Il repository.</param>
    /// <param name="baseBranch">Il ramo base.</param>
    /// <param name="branch">Il ramo.</param>
    /// <param name="ct">Annullamento.</param>
    Task<string> DiffStatAsync(string repositoryPath, string baseBranch, string branch, CancellationToken ct = default);

    /// <summary>
    /// Unisce i rami (con commit di merge) in un worktree temporaneo, senza toccare la cartella di lavoro di nessuno, e aggiorna il ramo base solo se non è in uso da un worktree.
    /// Se il ramo base è in uso il risultato resta su un ramo di appoggio.
    /// </summary>
    /// <param name="repositoryPath">Il repository.</param>
    /// <param name="baseBranch">Il ramo base.</param>
    /// <param name="branches">I rami da unire, nell'ordine.</param>
    /// <param name="message">Il messaggio del commit di merge.</param>
    /// <param name="fallbackBranch">Il nome del ramo di appoggio.</param>
    /// <param name="ct">Annullamento.</param>
    Task<MergeOutcome> MergeAsync(string repositoryPath, string baseBranch, IReadOnlyList<string> branches, string message, string fallbackBranch, CancellationToken ct = default);
}

/// <summary>Esegue git con la riga di comando.</summary>
public sealed class GitCli : IGitOps
{
    private const int MaxDiffChars = 2_000_000;
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);
    private readonly string _git;

    /// <summary>Usa il git indicato (default <c>git</c> nel PATH).</summary>
    public GitCli(string gitPath = "git") => _git = gitPath;

    /// <inheritdoc />
    public async Task<string?> HeadAsync(string repositoryPath, string branch, CancellationToken ct = default)
    {
        var r = await RunAsync(repositoryPath, ["rev-parse", "--verify", "--quiet", "refs/heads/" + branch + "^{commit}"], ct).ConfigureAwait(false);
        return r.ExitCode == 0 ? r.Output.Trim() : null;
    }

    /// <inheritdoc />
    public async Task<string> DiffAsync(string repositoryPath, string baseBranch, string branch, CancellationToken ct = default)
    {
        var r = await RunAsync(repositoryPath, ["diff", "-U0", "--no-color", "--no-ext-diff", $"refs/heads/{baseBranch}...refs/heads/{branch}"], ct).ConfigureAwait(false);
        return r.Output.Length > MaxDiffChars ? r.Output[..MaxDiffChars] : r.Output;
    }

    /// <inheritdoc />
    public async Task<string> DiffStatAsync(string repositoryPath, string baseBranch, string branch, CancellationToken ct = default) =>
        (await RunAsync(repositoryPath, ["diff", "--stat", "--no-color", "--no-ext-diff", $"refs/heads/{baseBranch}...refs/heads/{branch}"], ct).ConfigureAwait(false)).Output.Trim();

    /// <inheritdoc />
    public async Task<MergeOutcome> MergeAsync(string repositoryPath, string baseBranch, IReadOnlyList<string> branches, string message, string fallbackBranch, CancellationToken ct = default)
    {
        var baseSha = await HeadAsync(repositoryPath, baseBranch, ct).ConfigureAwait(false);
        if (baseSha is null)
            return new MergeOutcome(false, null, $"Il ramo base '{baseBranch}' non esiste.");
        var shas = new List<string>();
        foreach (var b in branches)
        {
            var sha = await HeadAsync(repositoryPath, b, ct).ConfigureAwait(false);
            if (sha is null)
                return new MergeOutcome(false, null, $"Il ramo '{b}' non esiste.");
            shas.Add(sha);
        }

        var temp = Path.Combine(Path.GetTempPath(), "wf-merge-" + Guid.NewGuid().ToString("N"));
        var add = await RunAsync(repositoryPath, ["worktree", "add", "--detach", temp, baseSha], ct).ConfigureAwait(false);
        if (add.ExitCode != 0)
            return new MergeOutcome(false, null, "Impossibile preparare il merge: " + Tail(add.Output));
        try
        {
            foreach (var sha in shas)
            {
                var merge = await RunAsync(temp, ["-c", "user.name=GECO Workforce", "-c", "user.email=workforce@localhost", "-c", "commit.gpgsign=false", "merge", "--no-ff", "-m", message, sha], ct).ConfigureAwait(false);
                if (merge.ExitCode != 0)
                {
                    await RunAsync(temp, ["merge", "--abort"], ct).ConfigureAwait(false);
                    return new MergeOutcome(false, null, "Il merge ha conflitti: va risolto a mano (lo sviluppatore deve aggiornare il ramo). " + Tail(merge.Output));
                }
            }
            var head = (await RunAsync(temp, ["rev-parse", "HEAD"], ct).ConfigureAwait(false)).Output.Trim();

            // Il ramo base si aggiorna solo se nessun worktree lo ha in uso (altrimenti la sua cartella diventerebbe incoerente).
            var worktrees = (await RunAsync(repositoryPath, ["worktree", "list", "--porcelain"], ct).ConfigureAwait(false)).Output;
            if (worktrees.Split('\n').Any(l => l.Trim() == "branch refs/heads/" + baseBranch))
            {
                await RunAsync(repositoryPath, ["branch", "-f", fallbackBranch, head], ct).ConfigureAwait(false);
                return new MergeOutcome(false, head, $"Il ramo '{baseBranch}' è aperto in una cartella di lavoro: il merge è pronto sul ramo '{fallbackBranch}' ({head[..8]}). Uniscilo tu con: git merge {fallbackBranch}");
            }
            var update = await RunAsync(repositoryPath, ["update-ref", "refs/heads/" + baseBranch, head, baseSha], ct).ConfigureAwait(false);
            return update.ExitCode == 0
                ? new MergeOutcome(true, head, $"Unito su '{baseBranch}' ({head[..8]}).")
                : new MergeOutcome(false, head, "Il ramo base è cambiato nel frattempo: rifai la verifica. " + Tail(update.Output));
        }
        finally
        {
            await RunAsync(repositoryPath, ["worktree", "remove", "--force", temp], ct).ConfigureAwait(false);
        }
    }

    internal async Task<(int ExitCode, string Output)> RunAsync(string workingDirectory, IReadOnlyList<string> args, CancellationToken ct)
    {
        var info = new ProcessStartInfo(_git) { WorkingDirectory = workingDirectory, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
        foreach (var a in args)
            info.ArgumentList.Add(a);
        info.Environment["GIT_TERMINAL_PROMPT"] = "0";
        using var process = Process.Start(info) ?? throw new InvalidOperationException("git non si avvia.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(Timeout);
        var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var error = process.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            return (process.ExitCode, await output.ConfigureAwait(false) + await error.ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            throw;
        }
    }

    private static string Tail(string text) => text.Length > 400 ? text[^400..] : text;
}
