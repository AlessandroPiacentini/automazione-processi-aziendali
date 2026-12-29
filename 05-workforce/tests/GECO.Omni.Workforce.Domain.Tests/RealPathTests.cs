using System.Diagnostics;
using GECO.Omni.Workforce.Domain;
using Xunit;

namespace GECO.Omni.Workforce.Domain.Tests;

/// <summary>I percorsi reali (link risolti): è ciò che il relay dell'hook sul nodo allega alla richiesta (ADR-014).</summary>
public sealed class RealPathTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wf-real-" + Guid.NewGuid().ToString("N"));
    private readonly string _work;
    private readonly string _outside;

    public RealPathTests()
    {
        _work = Path.Combine(_dir, "ws");
        _outside = Path.Combine(_dir, "fuori");
        Directory.CreateDirectory(Path.Combine(_work, "src"));
        Directory.CreateDirectory(_outside);
        File.WriteAllText(Path.Combine(_outside, "segreto.txt"), "x");
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    /// <summary>Una giunzione (come un link simbolico di cartella, ma senza privilegi di amministratore): <c>ws/uscita</c> → <c>fuori</c>.</summary>
    private bool TryJunction()
    {
        if (!OperatingSystem.IsWindows())
        {
            try { Directory.CreateSymbolicLink(Path.Combine(_work, "uscita"), _outside); return true; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
        }
        var psi = new ProcessStartInfo("cmd.exe") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        psi.ArgumentList.Add("/c");
        psi.ArgumentList.Add($"mklink /J \"{Path.Combine(_work, "uscita")}\" \"{_outside}\"");
        using var p = Process.Start(psi)!;
        p.WaitForExit();
        return p.ExitCode == 0;
    }

    [Fact]
    public void Un_percorso_normale_resta_se_stesso_anche_se_non_esiste_ancora()
    {
        Assert.Equal(Path.Combine(_work, "src", "A.cs"), WorkspacePaths.Canonicalize(Path.Combine(_work, "src", "A.cs")));
        Assert.Equal(Path.Combine(_work, "src", "nuova", "B.cs"), WorkspacePaths.Canonicalize("src/nuova/B.cs", _work));
        Assert.Equal(Path.Combine(_work, "src"), WorkspacePaths.Canonicalize("src/", _work));
    }

    [Fact]
    public void Una_giunzione_che_esce_dal_worktree_si_risolve_nella_sua_destinazione_reale()
    {
        if (!TryJunction()) return; // senza la possibilità di creare il collegamento non c'è nulla da provare
        var real = WorkspacePaths.Canonicalize("uscita/segreto.txt", _work);

        Assert.Equal(Path.Combine(_outside, "segreto.txt"), real);
        Assert.False(WorkspacePaths.IsWithin(_work, real!));
        // il percorso scritto dall'agente, invece, SEMBRA dentro: per questo serve il percorso reale
        Assert.Equal(Path.Combine(_work, "uscita", "nuovo.txt"), Path.GetFullPath(Path.Combine(_work, "uscita", "nuovo.txt")));
        Assert.Equal(Path.Combine(_outside, "nuovo.txt"), WorkspacePaths.Canonicalize("uscita/nuovo.txt", _work)); // anche un file ancora da creare
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Un_percorso_vuoto_non_ha_un_percorso_reale(string path) => Assert.Null(WorkspacePaths.Canonicalize(path));

    [Fact]
    public void Un_percorso_con_un_carattere_nullo_non_ha_un_percorso_reale() => Assert.Null(WorkspacePaths.Canonicalize("a\0b"));
}
