using System.Diagnostics;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using GECO.Omni.Workforce.Registry;

namespace GECO.Omni.Workforce.Orchestration;

/// <summary>Cosa verificare.</summary>
/// <param name="Repository">Il repository con i suoi comandi (decisi dal CEO).</param>
/// <param name="Ref">Il ramo dello sviluppatore, o il ramo base per la baseline.</param>
/// <param name="AcceptanceRef">Il ramo dei test di accettazione da unire prima di eseguire (opzionale).</param>
/// <param name="CommandTimeout">Il tempo massimo per ogni comando.</param>
/// <param name="MeasureCoverage">Se calcolare la copertura delle righe modificate.</param>
public sealed record VerificationRequest(RepositoryDefinition Repository, string Ref, string? AcceptanceRef, TimeSpan CommandTimeout, bool MeasureCoverage);

/// <summary>L'esito di una verifica, raccolto dal codice.</summary>
/// <param name="Sha">Il commit del ramo.</param>
/// <param name="AcceptanceSha">Il commit dei test di accettazione.</param>
/// <param name="BuildOk">Build (null = non prevista).</param>
/// <param name="Tests">Test della suite.</param>
/// <param name="AcceptanceOk">Accettazione (null = non prevista).</param>
/// <param name="CoveragePercent">Copertura delle righe modificate (null = non misurabile).</param>
/// <param name="LogTail">Ultime righe dell'output dei comandi falliti.</param>
public sealed record VerificationReport(string Sha, string? AcceptanceSha, bool? BuildOk, IReadOnlyList<TestResult> Tests, bool? AcceptanceOk, double? CoveragePercent, string LogTail);

/// <summary>Esegue build, test, accettazione e copertura di un ramo, in una cartella temporanea.</summary>
public interface IVerificationRunner
{
    /// <summary>Esegue la verifica.</summary>
    /// <param name="request">Cosa verificare.</param>
    /// <param name="ct">Annullamento.</param>
    Task<VerificationReport> RunAsync(VerificationRequest request, CancellationToken ct = default);
}

/// <summary>
/// La verifica vera: un worktree temporaneo del ramo, i comandi del reparto (scritti dal CEO nella configurazione, mai da un agente) eseguiti con un tempo massimo, i risultati letti da file TRX,
/// JUnit e Cobertura. L'ambiente dei comandi non contiene variabili che sembrano segreti.
/// </summary>
public sealed class ProcessVerificationRunner : IVerificationRunner
{
    private const string ResultsPlaceholder = "{results}";
    private readonly GitCli _git;

    /// <summary>Crea il runner sul git indicato.</summary>
    public ProcessVerificationRunner(GitCli? git = null) => _git = git ?? new GitCli();

    /// <inheritdoc />
    public async Task<VerificationReport> RunAsync(VerificationRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var repo = request.Repository;
        var sha = await _git.HeadAsync(repo.Path, request.Ref, ct).ConfigureAwait(false) ?? throw new InvalidOperationException($"Il ramo '{request.Ref}' non esiste.");
        string? acceptanceSha = null;
        if (request.AcceptanceRef is not null)
            acceptanceSha = await _git.HeadAsync(repo.Path, request.AcceptanceRef, ct).ConfigureAwait(false) ?? throw new InvalidOperationException($"Il ramo '{request.AcceptanceRef}' non esiste.");

        var root = Path.Combine(Path.GetTempPath(), "wf-verify-" + Guid.NewGuid().ToString("N"));
        var work = Path.Combine(root, "work");
        var log = new StringBuilder();
        Directory.CreateDirectory(root);
        var add = await _git.RunAsync(repo.Path, ["worktree", "add", "--detach", work, sha], ct).ConfigureAwait(false);
        if (add.ExitCode != 0)
            throw new InvalidOperationException("Impossibile preparare la cartella di verifica: " + add.Output);
        try
        {
            if (acceptanceSha is not null)
            {
                var merge = await _git.RunAsync(work, ["-c", "user.name=GECO Workforce", "-c", "user.email=workforce@localhost", "-c", "commit.gpgsign=false", "merge", "--no-edit", acceptanceSha], ct).ConfigureAwait(false);
                if (merge.ExitCode != 0)
                {
                    await _git.RunAsync(work, ["merge", "--abort"], ct).ConfigureAwait(false);
                    return new VerificationReport(sha, acceptanceSha, false, [], false, null, "I test di accettazione non si uniscono al ramo (conflitto): " + Tail(merge.Output));
                }
            }

            bool? build = null;
            if (!string.IsNullOrWhiteSpace(repo.BuildCommand))
            {
                var r = await RunCommandAsync(repo.BuildCommand!, work, Path.Combine(root, "build"), request.CommandTimeout, ct).ConfigureAwait(false);
                build = r.ExitCode == 0;
                if (!build.Value)
                    log.AppendLine("[build] " + Tail(r.Output));
            }

            var tests = new List<TestResult>();
            if (build != false && !string.IsNullOrWhiteSpace(repo.TestCommand))
            {
                var results = Path.Combine(root, "test");
                var r = await RunCommandAsync(repo.TestCommand!, work, results, request.CommandTimeout, ct).ConfigureAwait(false);
                tests.AddRange(TestResultParser.ParseDirectory(results));
                if (r.ExitCode != 0 && !tests.Any(t => t.Outcome == "failed"))
                    tests.Add(new TestResult("<comando di test>", "failed"));
                if (r.ExitCode != 0)
                    log.AppendLine("[test] " + Tail(r.Output));
            }

            bool? acceptance = null;
            if (build != false && !string.IsNullOrWhiteSpace(repo.AcceptanceCommand) && acceptanceSha is not null)
            {
                var results = Path.Combine(root, "accept");
                var r = await RunCommandAsync(repo.AcceptanceCommand!, work, results, request.CommandTimeout, ct).ConfigureAwait(false);
                var parsed = TestResultParser.ParseDirectory(results);
                acceptance = r.ExitCode == 0 && !parsed.Any(t => t.Outcome == "failed");
                if (!acceptance.Value)
                    log.AppendLine("[accettazione] " + Tail(r.Output));
            }

            double? coverage = null;
            if (build != false && request.MeasureCoverage && !string.IsNullOrWhiteSpace(repo.CoverageCommand))
            {
                var results = Path.Combine(root, "coverage");
                var r = await RunCommandAsync(repo.CoverageCommand!, work, results, request.CommandTimeout, ct).ConfigureAwait(false);
                if (r.ExitCode == 0)
                {
                    var diff = await _git.DiffAsync(repo.Path, repo.BaseBranch, request.Ref, ct).ConfigureAwait(false);
                    coverage = CoverageCalculator.ChangedLineCoverage(diff, CoverageCalculator.ReadCobertura(results));
                }
                else
                {
                    log.AppendLine("[copertura] " + Tail(r.Output));
                }
            }
            return new VerificationReport(sha, acceptanceSha, build, tests, acceptance, coverage, log.ToString().Trim());
        }
        finally
        {
            await _git.RunAsync(repo.Path, ["worktree", "remove", "--force", work], CancellationToken.None).ConfigureAwait(false);
            try { Directory.Delete(root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static async Task<(int ExitCode, string Output)> RunCommandAsync(string command, string workingDirectory, string resultsDirectory, TimeSpan timeout, CancellationToken ct)
    {
        Directory.CreateDirectory(resultsDirectory);
        var text = command.Replace(ResultsPlaceholder, resultsDirectory, StringComparison.Ordinal);
        // Su Windows la riga di comando si passa intera a cmd (con /s toglie le virgolette esterne): una lista di argomenti metterebbe un backslash davanti alle virgolette interne, che cmd non capisce.
        var info = OperatingSystem.IsWindows() ? new ProcessStartInfo("cmd.exe") { Arguments = "/d /s /c \"" + text + "\"" } : new ProcessStartInfo("/bin/sh", ["-c", text]);
        info.WorkingDirectory = workingDirectory;
        info.RedirectStandardOutput = true;
        info.RedirectStandardError = true;
        info.UseShellExecute = false;
        info.CreateNoWindow = true;
        foreach (var name in info.Environment.Keys.Where(k => k.Contains("TOKEN", StringComparison.OrdinalIgnoreCase) || k.Contains("SECRET", StringComparison.OrdinalIgnoreCase)
                     || k.Contains("PASSWORD", StringComparison.OrdinalIgnoreCase) || k.Contains("API_KEY", StringComparison.OrdinalIgnoreCase)).ToList())
            info.Environment.Remove(name);
        info.Environment["CI"] = "true";

        using var process = Process.Start(info) ?? throw new InvalidOperationException("Il comando non si avvia.");
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        var output = new StringBuilder();
        var read = Task.WhenAll(Pump(process.StandardOutput, output), Pump(process.StandardError, output));
        try
        {
            await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
            await read.ConfigureAwait(false);
            return (process.ExitCode, output.ToString());
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            return (-1, output + $"{Environment.NewLine}[interrotto dopo {timeout.TotalMinutes:0.#} minuti]");
        }
    }

    private static async Task Pump(StreamReader reader, StringBuilder sink)
    {
        var buffer = new char[4096];
        int n;
        while ((n = await reader.ReadAsync(buffer).ConfigureAwait(false)) > 0)
        {
            lock (sink)
            {
                if (sink.Length < 200_000)
                    sink.Append(buffer, 0, n);
            }
        }
    }

    private static string Tail(string text) => text.Length > 1200 ? "…" + text[^1200..] : text;
}

/// <summary>Legge gli esiti dei test dai formati comuni (TRX di .NET, JUnit XML).</summary>
public static class TestResultParser
{
    /// <summary>Tutti i file <c>*.trx</c> e <c>*.xml</c> JUnit della cartella.</summary>
    /// <param name="directory">La cartella dei risultati.</param>
    public static IReadOnlyList<TestResult> ParseDirectory(string directory)
    {
        var list = new List<TestResult>();
        if (!Directory.Exists(directory))
            return list;
        foreach (var file in Directory.GetFiles(directory, "*.*", SearchOption.AllDirectories).Where(f => f.EndsWith(".trx", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)).OrderBy(f => f, StringComparer.Ordinal))
        {
            XDocument doc;
            try { doc = Load(file); }
            catch (XmlException) { continue; }
            list.AddRange(Parse(doc));
        }
        return list;
    }

    /// <summary>Esiti di un documento TRX o JUnit.</summary>
    /// <param name="doc">Il documento.</param>
    public static IEnumerable<TestResult> Parse(XDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        foreach (var r in doc.Descendants().Where(e => e.Name.LocalName == "UnitTestResult"))
        {
            var name = (string?)r.Attribute("testName");
            if (name is null)
                continue;
            yield return new TestResult(name, ((string?)r.Attribute("outcome"))?.ToLowerInvariant() switch { "passed" => "passed", "notexecuted" or "inconclusive" => "skipped", _ => "failed" });
        }
        foreach (var c in doc.Descendants().Where(e => e.Name.LocalName == "testcase"))
        {
            var name = $"{(string?)c.Attribute("classname")}.{(string?)c.Attribute("name")}".Trim('.');
            var failed = c.Elements().Any(e => e.Name.LocalName is "failure" or "error");
            var skipped = c.Elements().Any(e => e.Name.LocalName == "skipped");
            yield return new TestResult(name, failed ? "failed" : skipped ? "skipped" : "passed");
        }
    }

    private static XDocument Load(string file)
    {
        using var reader = XmlReader.Create(file, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersFromEntities = 0 });
        return XDocument.Load(reader);
    }

    internal static XDocument LoadSafe(string file) => Load(file);
}

/// <summary>Copertura delle sole righe modificate: dal diff <c>-U0</c> e da un file Cobertura.</summary>
public static class CoverageCalculator
{
    /// <summary>Le righe aggiunte o modificate per file (percorsi con <c>/</c>).</summary>
    /// <param name="diff">Un diff unificato <c>-U0</c>.</param>
    public static Dictionary<string, HashSet<int>> ChangedLines(string diff)
    {
        var result = new Dictionary<string, HashSet<int>>(StringComparer.OrdinalIgnoreCase);
        string? file = null;
        foreach (var raw in diff.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.StartsWith("+++ ", StringComparison.Ordinal))
            {
                file = line.StartsWith("+++ b/", StringComparison.Ordinal) ? line[6..] : null;
                if (file is not null)
                    result.TryAdd(file, []);
            }
            else if (file is not null && line.StartsWith("@@", StringComparison.Ordinal))
            {
                var plus = line.IndexOf('+', StringComparison.Ordinal);
                var end = line.IndexOf(' ', plus + 1);
                var spec = line[(plus + 1)..(end < 0 ? line.Length : end)];
                var parts = spec.Split(',');
                if (!int.TryParse(parts[0], out var start))
                    continue;
                var count = parts.Length > 1 && int.TryParse(parts[1], out var c) ? c : 1;
                for (var i = 0; i < count; i++)
                    result[file].Add(start + i);
            }
        }
        return result;
    }

    /// <summary>Le righe coperte e non coperte per file, da tutti i file Cobertura della cartella.</summary>
    /// <param name="directory">La cartella dei risultati.</param>
    public static Dictionary<string, Dictionary<int, bool>> ReadCobertura(string directory)
    {
        var map = new Dictionary<string, Dictionary<int, bool>>(StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(directory))
            return map;
        foreach (var file in Directory.GetFiles(directory, "*.xml", SearchOption.AllDirectories))
        {
            XDocument doc;
            try { doc = TestResultParser.LoadSafe(file); }
            catch (XmlException) { continue; }
            foreach (var cls in doc.Descendants("class"))
            {
                var name = ((string?)cls.Attribute("filename") ?? string.Empty).Replace('\\', '/');
                if (name.Length == 0)
                    continue;
                if (!map.TryGetValue(name, out var lines))
                    map[name] = lines = [];
                foreach (var l in cls.Descendants("line"))
                {
                    if (int.TryParse((string?)l.Attribute("number"), out var n) && int.TryParse((string?)l.Attribute("hits"), out var hits))
                        lines[n] = lines.GetValueOrDefault(n) || hits > 0;
                }
            }
        }
        return map;
    }

    /// <summary>La percentuale di righe modificate e misurabili che sono coperte; null se nessuna riga modificata è misurabile.</summary>
    /// <param name="diff">Il diff <c>-U0</c>.</param>
    /// <param name="coverage">La copertura per file.</param>
    public static double? ChangedLineCoverage(string diff, Dictionary<string, Dictionary<int, bool>> coverage)
    {
        var covered = 0;
        var measurable = 0;
        foreach (var (file, lines) in ChangedLines(diff))
        {
            var entry = coverage.FirstOrDefault(kv => file.EndsWith(kv.Key.TrimStart('/'), StringComparison.OrdinalIgnoreCase) || kv.Key.EndsWith(file, StringComparison.OrdinalIgnoreCase));
            if (entry.Value is null)
                continue;
            foreach (var n in lines)
            {
                if (!entry.Value.TryGetValue(n, out var isCovered))
                    continue;
                measurable++;
                if (isCovered)
                    covered++;
            }
        }
        return measurable == 0 ? null : 100.0 * covered / measurable;
    }
}
