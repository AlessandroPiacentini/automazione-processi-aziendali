using System.Text.Json;
using System.Text.RegularExpressions;

namespace GECO.Corso.Import;

public sealed record UploadOptions(
    string Host,
    string Remote,
    string Out,
    HashSet<string>? Only,
    int Port,
    string? Key);

/// <summary>Stato locale di una lezione caricata: impronta della cartella HLS + sha degli allegati verificati sul server.</summary>
public sealed record UploadLessonState(string Fingerprint, Dictionary<string, string> Attachments);

/// <summary>Upload con soli ssh/scp (Windows OpenSSH, niente rsync). Lo stato locale si scrive solo dopo la verifica remota.</summary>
public sealed partial class Uploader
{
    public const string StateFileName = ".upload-state.json";

    [GeneratedRegex(@"^[A-Za-z0-9._-]+$")]
    private static partial Regex Token();

    [GeneratedRegex(@"^/[A-Za-z0-9._/-]*$")]
    private static partial Regex RemotePath();

    [GeneratedRegex(@"^([A-Za-z0-9._-]+@)?[A-Za-z0-9._-]+$")]
    private static partial Regex HostRegex();

    [GeneratedRegex(@"^[0-9a-f]{64}$")]
    private static partial Regex Sha();

    private readonly IProcessRunner _runner;
    private readonly TextWriter _log;
    private readonly string _ssh;
    private readonly string _scp;

    public Uploader(IProcessRunner runner, TextWriter log, string sshPath = "ssh", string scpPath = "scp")
    {
        _runner = runner;
        _log = log;
        _ssh = sshPath;
        _scp = scpPath;
    }

    // --- validazione ---

    public static string ValidateHost(string host)
    {
        if (!HostRegex().IsMatch(host) || host.StartsWith('-'))
            throw new ArgumentException($"Host non valido: '{host}' (atteso utente@indirizzo).");
        return host;
    }

    public static string ValidateRemoteRoot(string remote)
    {
        remote = remote.Length > 1 ? remote.TrimEnd('/') : remote;
        if (!RemotePath().IsMatch(remote) || remote.Contains("..") || remote.Contains("//") || remote == "/")
            throw new ArgumentException($"Percorso remoto non valido: '{remote}' (ammessi solo A-Z a-z 0-9 . _ - /, assoluto, non la radice).");
        return remote;
    }

    public static string ValidateToken(string value, string what)
    {
        if (!Token().IsMatch(value) || value is "." or ".." || value.StartsWith('-'))
            throw new ArgumentException($"{what} non valido: '{value}'.");
        return value;
    }

    // --- esecuzione ---

    public async Task<int> RunAsync(UploadOptions opt, CancellationToken ct = default)
    {
        var host = ValidateHost(opt.Host);
        var remote = ValidateRemoteRoot(opt.Remote);
        if (opt.Port is < 1 or > 65535) throw new ArgumentException("Porta non valida.");
        if (opt.Key is not null && opt.Key.StartsWith('-')) throw new ArgumentException("Percorso chiave non valido.");

        var lessons = ConvertedLessons(opt.Out).Where(n => opt.Only is null || opt.Only.Contains(n)).ToList();
        if (lessons.Count == 0)
        {
            _log.WriteLine("Nessuna lezione convertita da caricare (esegui prima 'convert').");
            return 1;
        }
        foreach (var n in lessons) ValidateToken(n, "Numero lezione");

        var state = LoadState(opt.Out);
        var failed = 0;
        var i = 0;
        foreach (var number in lessons)
        {
            i++;
            var prefix = $"[{i}/{lessons.Count}] {number}";
            try
            {
                var res = await UploadLessonAsync(host, remote, opt, number, state, ct);
                _log.WriteLine($"{prefix}: {res}");
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                failed++;
                _log.WriteLine($"{prefix}: ERRORE - {ex.Message}");
            }
        }
        _log.WriteLine(failed == 0 ? "Fatto." : $"Terminato con {failed} lezioni fallite.");
        return failed == 0 ? 0 : 1;
    }

    private async Task<string> UploadLessonAsync(string host, string remote, UploadOptions opt, string n,
        Dictionary<string, UploadLessonState> state, CancellationToken ct)
    {
        var localDir = Path.Combine(opt.Out, n);
        var sumsPath = Path.Combine(localDir, "SHA256SUMS");
        var manifest = JsonSerializer.Deserialize<LessonManifest>(File.ReadAllText(Path.Combine(localDir, "manifest.json")), JsonDefaults.Options)
                       ?? throw new InvalidOperationException("manifest.json illeggibile.");
        var fingerprint = Hashing.Sha256Text(File.ReadAllText(sumsPath));

        state.TryGetValue(n, out var old);
        var attState = old is null ? new Dictionary<string, string>() : new Dictionary<string, string>(old.Attachments);
        var videoChanged = old is null || old.Fingerprint != fingerprint;
        var changedAtt = new List<ManifestAttachment>();
        foreach (var a in manifest.Allegati)
        {
            ValidateToken(a.File, "Nome allegato");
            if (!Sha().IsMatch(a.Sha256)) throw new InvalidOperationException($"sha256 non valido per {a.File}.");
            if (!attState.TryGetValue(a.File, out var sha) || sha != a.Sha256) changedAtt.Add(a);
        }
        if (!videoChanged && changedAtt.Count == 0) return "invariata, saltata";

        var video = $"{remote}/video";
        var incoming = $"{video}/.incoming";
        var allegati = $"{remote}/allegati/{n}";

        // (1) cartelle di appoggio
        await SshAsync(host, opt, $"mkdir -p {incoming} {allegati}", "creazione cartelle remote", ct);

        if (videoChanged)
        {
            _log.WriteLine($"    carico la cartella HLS di {n}...");
            // (2) pulizia di un eventuale upload interrotto, poi copia. cwd = out così la sorgente è relativa (niente "D:" scambiato per host da scp).
            await SshAsync(host, opt, $"rm -rf {incoming}/{n}", "pulizia .incoming", ct);
            await ScpAsync(host, opt, ["-r", n], $"{incoming}/", opt.Out, "scp della cartella HLS", ct);
            // (3) verifica sul server
            await SshAsync(host, opt, $"cd {incoming}/{n} && sha256sum -c --quiet SHA256SUMS", "verifica sha256sum", ct);
            // (4) scambio
            await SshAsync(host, opt,
                $"chmod -R a+rX {incoming}/{n}; cd {video} && rm -rf .old-{n}; if [ -d {n} ]; then mv {n} .old-{n}; fi; mv .incoming/{n} {n} && rm -rf .old-{n}",
                "scambio cartelle", ct);
            // Verificato: ora si può registrare.
            state[n] = new UploadLessonState(fingerprint, attState);
            SaveState(opt.Out, state);
        }

        foreach (var a in changedAtt)
        {
            _log.WriteLine($"    allegato {a.File}");
            await ScpAsync(host, opt, [$"_allegati/{n}/{a.File}"], $"{allegati}/{a.File}", opt.Out, "scp allegato", ct);
            await SshAsync(host, opt,
                $"cd {allegati} && echo '{a.Sha256}  {a.File}' | sha256sum -c --quiet && chmod a+r {a.File}",
                "verifica allegato", ct);
            attState[a.File] = a.Sha256;
            state[n] = new UploadLessonState(state.TryGetValue(n, out var s) ? s.Fingerprint : "", attState);
            SaveState(opt.Out, state);
        }
        // Allegati rimossi in locale: ripulisce lo stato (i file restano sul server).
        var current = manifest.Allegati.Select(a => a.File).ToHashSet();
        if (attState.Keys.Any(k => !current.Contains(k)))
        {
            foreach (var k in attState.Keys.Where(k => !current.Contains(k)).ToList()) attState.Remove(k);
            if (state.TryGetValue(n, out var s2)) { state[n] = new UploadLessonState(s2.Fingerprint, attState); SaveState(opt.Out, state); }
        }

        return $"caricata e verificata{(videoChanged ? " (video)" : "")}{(changedAtt.Count > 0 ? $" ({changedAtt.Count} allegati)" : "")}";
    }

    // --- ssh / scp ---

    private List<string> CommonOptions(UploadOptions opt, string portFlag)
    {
        var a = new List<string> { portFlag, opt.Port.ToString(System.Globalization.CultureInfo.InvariantCulture) };
        if (!string.IsNullOrEmpty(opt.Key)) a.AddRange(["-i", opt.Key]);
        a.AddRange(["-o", "BatchMode=yes"]);
        return a;
    }

    private async Task SshAsync(string host, UploadOptions opt, string remoteCommand, string what, CancellationToken ct)
    {
        var args = CommonOptions(opt, "-p");
        args.Add(host);
        args.Add(remoteCommand); // unico argomento: comando remoto costruito solo da token validati
        var r = await _runner.RunAsync(_ssh, args, null, ct);
        if (!r.Ok) throw new InvalidOperationException($"{what} fallita (ssh codice {r.ExitCode}): {r.StdErr.Trim()}");
    }

    private async Task ScpAsync(string host, UploadOptions opt, string[] sources, string remoteDest, string workDir, string what, CancellationToken ct)
    {
        var args = CommonOptions(opt, "-P");
        args.AddRange(sources);
        args.Add($"{host}:{remoteDest}");
        var r = await _runner.RunAsync(_scp, args, workDir, ct);
        if (!r.Ok) throw new InvalidOperationException($"{what} fallita (scp codice {r.ExitCode}): {r.StdErr.Trim()}");
    }

    // --- elenco e stato ---

    [GeneratedRegex(@"^[0-9A-Z]+\.\d+$")]
    private static partial Regex LessonDirName();

    /// <summary>Cartelle di lezione già convertite (hanno manifest.json e SHA256SUMS), in ordine naturale.</summary>
    public static IReadOnlyList<string> ConvertedLessons(string outDir)
    {
        if (!Directory.Exists(outDir)) return [];
        return Directory.GetDirectories(outDir)
            .Select(Path.GetFileName)
            .OfType<string>()
            .Where(n => LessonDirName().IsMatch(n)
                        && File.Exists(Path.Combine(outDir, n, "manifest.json"))
                        && File.Exists(Path.Combine(outDir, n, "SHA256SUMS")))
            .OrderBy(n => n, Comparer<string>.Create(LessonFolderParser.CompareNumbers))
            .ToList();
    }

    public static Dictionary<string, UploadLessonState> LoadState(string outDir)
    {
        var path = Path.Combine(outDir, StateFileName);
        if (!File.Exists(path)) return new();
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, UploadLessonState>>(File.ReadAllText(path), JsonDefaults.Options) ?? new();
        }
        catch (JsonException) { return new(); }
    }

    public static void SaveState(string outDir, Dictionary<string, UploadLessonState> state)
    {
        var path = Path.Combine(outDir, StateFileName);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(state, JsonDefaults.Options), new System.Text.UTF8Encoding(false));
        File.Move(tmp, path, overwrite: true);
    }
}
