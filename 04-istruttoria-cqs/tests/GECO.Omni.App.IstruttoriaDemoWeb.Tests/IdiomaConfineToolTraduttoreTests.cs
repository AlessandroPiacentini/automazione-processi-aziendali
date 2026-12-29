using Xunit;

namespace GECO.Omni.App.IstruttoriaDemoWeb.Tests;

/// <summary>
/// Regola di prodotto (ORDINE-LAVORO-PRODOTTO-CQS.md, 31 agosto 2026 — "il difetto più grave di tutto
/// il progetto"): al confine tool→traduttore, l'assenza di una proprietà JSON attesa è SEMPRE un errore
/// dello strumento, mai un esito negativo — <c>TryGetProperty(x, out v) &amp;&amp; v.GetBoolean()</c>
/// tratta "lo strumento è fallito" esattamente come "il controllo è stato superato". Corretto una volta
/// (D1.1, su <c>coerente</c>), ripetuto identico su <c>match</c> (screening AML — un obbligo di legge
/// liberato in silenzio da uno strumento fallito) prima di essere generalizzato in
/// <see cref="GECO.Omni.App.IstruttoriaDemoWeb.Demo.LetturaAttesaJson"/>.
///
/// Non basta un helper che si può ignorare: questo test scansiona i sorgenti di
/// <c>GECO.Omni.App.IstruttoriaDemoWeb.Demo</c> e fallisce se <c>.GetBoolean()</c> compare fuori da
/// <c>LetturaAttesaJson.cs</c>, l'UNICO file autorizzato a chiamarlo — un punto unico per leggere un
/// booleano atteso dal JSON di un tool, reso impossibile da aggirare copiando di nuovo l'idioma vecchio
/// in un nuovo <c>Su*Completato</c> senza far fallire la build dei test.
/// </summary>
public sealed class IdiomaConfineToolTraduttoreTests
{
    [Fact]
    public void GetBoolean_compare_solo_in_LetturaAttesaJson()
    {
        var cartellaDemo = Path.Combine(RepoRoot(), "src", "GECO.Omni.App.IstruttoriaDemoWeb", "Demo");
        Assert.True(Directory.Exists(cartellaDemo), $"Cartella non trovata: {cartellaDemo}");

        var trasgressori = new List<string>();
        foreach (var file in Directory.GetFiles(cartellaDemo, "*.cs", SearchOption.TopDirectoryOnly))
        {
            if (Path.GetFileName(file) == "LetturaAttesaJson.cs")
                continue;

            var righe = File.ReadAllLines(file);
            for (var i = 0; i < righe.Length; i++)
            {
                if (righe[i].Contains(".GetBoolean()", StringComparison.Ordinal))
                    trasgressori.Add($"{Path.GetFileName(file)}:{i + 1}: {righe[i].Trim()}");
            }
        }

        Assert.True(trasgressori.Count == 0,
            "'.GetBoolean()' chiamato fuori da LetturaAttesaJson.cs — un booleano ATTESO dal JSON di un " +
            "tool va letto con LetturaAttesaJson.ProvaLeggere(...), mai con TryGetProperty(...) && " +
            $".GetBoolean() (assente == fallito, non falso). Trovato in:\n{string.Join("\n", trasgressori)}");
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "rubrics")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Impossibile trovare la radice del repo.");
    }
}
