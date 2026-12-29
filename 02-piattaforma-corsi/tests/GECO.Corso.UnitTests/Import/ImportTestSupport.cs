using GECO.Corso.Import;

namespace GECO.Corso.UnitTests.Import;

/// <summary>Cartella temporanea eliminata a fine test.</summary>
public sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "corso-import-" + Guid.NewGuid().ToString("N"));

    public TempDir() => Directory.CreateDirectory(Path);

    public string Combine(params string[] parts) => System.IO.Path.Combine([Path, .. parts]);

    public string Touch(string relative, string content = "x")
    {
        var full = System.IO.Path.Combine(Path, relative);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
        return full;
    }

    public string Dir(string relative)
    {
        var full = System.IO.Path.Combine(Path, relative);
        Directory.CreateDirectory(full);
        return full;
    }

    public void Dispose()
    {
        try { Directory.Delete(Path, true); } catch { /* best effort */ }
    }
}

public sealed record RecordedCall(string FileName, IReadOnlyList<string> Args, string? WorkingDirectory)
{
    public string Line => FileName + " " + string.Join(" ", Args);
}

/// <summary>Runner finto: registra le chiamate e delega a un handler. Non lancia mai processi veri.</summary>
public sealed class FakeProcessRunner : IProcessRunner
{
    public List<RecordedCall> Calls { get; } = [];
    public Func<RecordedCall, ProcessResult> Handler { get; set; } = _ => new ProcessResult(0, "", "");

    public Task<ProcessResult> RunAsync(string fileName, IReadOnlyList<string> args, string? workingDirectory = null, CancellationToken ct = default)
    {
        var call = new RecordedCall(fileName, args.ToList(), workingDirectory);
        Calls.Add(call);
        return Task.FromResult(Handler(call));
    }
}
