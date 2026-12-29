using System.Diagnostics;

namespace GECO.Omni.Workforce.NodeAgent;

/// <summary>
/// Rileva le capacità provando davvero: un comando che parte ed esce con 0 (<c>claude --version</c>, <c>ffmpeg -version</c>) o un percorso che esiste
/// (una cartella di repository, il profilo di Chrome). Una capacità senza controllo configurato <b>non viene mai dichiarata</b>: meglio un task in coda
/// che un task assegnato a un nodo che non può eseguirlo.
/// </summary>
public sealed class ProcessCapabilityProbe : ICapabilityProbe
{
    private readonly Dictionary<string, Func<CancellationToken, Task<bool>>> _checks = new(StringComparer.Ordinal);

    /// <summary>La capacità c'è se il comando parte ed esce con 0 entro 10 secondi.</summary>
    public ProcessCapabilityProbe WhenCommandSucceeds(string capability, string command, params string[] args)
    {
        _checks[capability] = ct => RunAsync(command, args, ct);
        return this;
    }

    /// <summary>La capacità c'è se il file o la cartella esiste.</summary>
    public ProcessCapabilityProbe WhenPathExists(string capability, string path)
    {
        _checks[capability] = _ => Task.FromResult(File.Exists(path) || Directory.Exists(path));
        return this;
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<string>> DetectAsync(CancellationToken ct)
    {
        var present = new List<string>();
        foreach (var (capability, check) in _checks)
        {
            try
            {
                if (await check(ct).ConfigureAwait(false))
                    present.Add(capability);
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
            {
                // il comando non esiste o non parte: la capacità non c'è
            }
        }
        return present;
    }

    private static async Task<bool> RunAsync(string command, string[] args, CancellationToken ct)
    {
        var info = new ProcessStartInfo(command) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in args)
            info.ArgumentList.Add(a);
        using var process = Process.Start(info) ?? throw new InvalidOperationException("Processo non avviato.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            return process.ExitCode == 0;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            process.Kill(true);
            return false;
        }
    }
}
