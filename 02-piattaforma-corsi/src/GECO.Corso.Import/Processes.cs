using System.Diagnostics;
using System.Text;

namespace GECO.Corso.Import;

/// <summary>Esito di un processo esterno.</summary>
public sealed record ProcessResult(int ExitCode, string StdOut, string StdErr)
{
    public bool Ok => ExitCode == 0;
}

/// <summary>Esecuzione di processi esterni (ffmpeg, ffprobe, ssh, scp). Dietro interfaccia così i test non lanciano nulla.</summary>
public interface IProcessRunner
{
    Task<ProcessResult> RunAsync(string fileName, IReadOnlyList<string> args, string? workingDirectory = null, CancellationToken ct = default);
}

/// <summary>Implementazione reale: sempre ArgumentList, mai stringhe concatenate per la shell locale.</summary>
public sealed class ProcessRunner : IProcessRunner
{
    public async Task<ProcessResult> RunAsync(string fileName, IReadOnlyList<string> args, string? workingDirectory = null, CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo(fileName)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        if (workingDirectory is not null) psi.WorkingDirectory = workingDirectory;
        foreach (var a in args) psi.ArgumentList.Add(a);

        using var p = new Process { StartInfo = psi };
        p.Start();
        p.StandardInput.Close();
        var outTask = p.StandardOutput.ReadToEndAsync(ct);
        var errTask = ReadTailAsync(p.StandardError, 32 * 1024, ct);
        try
        {
            await p.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(entireProcessTree: true); } catch { /* già terminato */ }
            throw;
        }
        return new ProcessResult(p.ExitCode, await outTask, await errTask);
    }

    // Tiene solo la coda dello stderr: ffmpeg può essere molto verboso.
    private static async Task<string> ReadTailAsync(StreamReader reader, int max, CancellationToken ct)
    {
        var sb = new StringBuilder();
        var buf = new char[4096];
        int n;
        while ((n = await reader.ReadAsync(buf.AsMemory(), ct)) > 0)
        {
            sb.Append(buf, 0, n);
            if (sb.Length > max * 2) sb.Remove(0, sb.Length - max);
        }
        return sb.Length > max ? sb.ToString(sb.Length - max, max) : sb.ToString();
    }
}

/// <summary>Ricerca di ffmpeg/ffprobe: PATH, poi %LOCALAPPDATA%\Microsoft\WinGet\Links.</summary>
public static class ToolLocator
{
    public static string Find(string name)
    {
        var exeName = OperatingSystem.IsWindows() ? name + ".exe" : name;
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var c = Path.Combine(dir.Trim('"'), exeName);
                if (File.Exists(c)) return c;
            }
            catch (ArgumentException) { /* voce di PATH non valida */ }
        }
        var local = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        if (!string.IsNullOrEmpty(local))
        {
            var c = Path.Combine(local, "Microsoft", "WinGet", "Links", exeName);
            if (File.Exists(c)) return c;
        }
        throw new FileNotFoundException($"{name} non trovato (né nel PATH né in WinGet\\Links).");
    }
}
