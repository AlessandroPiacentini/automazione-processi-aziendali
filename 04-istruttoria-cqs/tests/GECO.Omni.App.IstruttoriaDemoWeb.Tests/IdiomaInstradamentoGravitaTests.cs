using Xunit;

namespace GECO.Omni.App.IstruttoriaDemoWeb.Tests;

/// <summary>
/// Punto Policy Cliente — stesso principio di
/// <see cref="IdiomaConfineToolTraduttoreTests"/>: un helper a punto unico
/// (<c>GECO.Omni.Istruttoria.InstradamentoEsito.Instrada</c>, Istruttoria.Abstractions) non basta se si
/// può ignorare copiando di nuovo un confronto diretto su <c>GravitaValori.*</c> in un nuovo
/// <c>Su*Completato</c>. Trovato prima di costruire l'helper: tre copie divergenti dello stesso
/// instradamento gravità→canale in <c>LiveTranslatorGenerico.cs</c> (confronti "violato", confronti
/// "indeterminato", giudice) — unificate, ma senza un guardiano una quarta copia (validatori, campi
/// obbligatorio) tornerebbe a essere possibile senza che nessuna build fallisca.
///
/// <para>
/// Silenzio deve restare l'UNICO modo in cui un esito sparisce (<see cref="GECO.Omni.Istruttoria.CanaleEsito.Silenzio"/>)
/// — nessun produttore in <c>Demo/</c> può decidere da solo se un rilievo compare o no confrontando
/// <c>GravitaValori.*</c> direttamente: deve sempre passare da <c>InstradamentoEsito.Instrada</c>.
/// </para>
/// </summary>
public sealed class IdiomaInstradamentoGravitaTests
{
    [Fact]
    public void GravitaValori_non_compare_mai_fuori_da_InstradamentoEsito()
    {
        var cartellaDemo = Path.Combine(RepoRoot(), "src", "GECO.Omni.App.IstruttoriaDemoWeb", "Demo");
        Assert.True(Directory.Exists(cartellaDemo), $"Cartella non trovata: {cartellaDemo}");

        var trasgressori = new List<string>();
        foreach (var file in Directory.GetFiles(cartellaDemo, "*.cs", SearchOption.TopDirectoryOnly))
        {
            var righe = File.ReadAllLines(file);
            for (var i = 0; i < righe.Length; i++)
            {
                var riga = righe[i];
                var trimmed = riga.TrimStart();
                if (trimmed.StartsWith("//", StringComparison.Ordinal))
                    continue; // un commento che ne parla non è un bypass del punto unico

                if (riga.Contains("GravitaValori.", StringComparison.Ordinal))
                    trasgressori.Add($"{Path.GetFileName(file)}:{i + 1}: {riga.Trim()}");
            }
        }

        Assert.True(trasgressori.Count == 0,
            "'GravitaValori.' usato direttamente in App.IstruttoriaDemoWeb/Demo — l'instradamento " +
            "gravità→canale deve sempre passare da InstradamentoEsito.Instrada (Istruttoria.Abstractions), " +
            $"mai un confronto diretto che può divergere dalle altre copie. Trovato in:\n{string.Join("\n", trasgressori)}");
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "rubrics")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Impossibile trovare la radice del repo.");
    }
}
