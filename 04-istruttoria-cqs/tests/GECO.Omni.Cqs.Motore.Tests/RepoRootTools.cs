using GECO.Omni.Istruttoria;
using GECO.Omni.Istruttoria.Tools;
namespace GECO.Omni.Cqs.Motore.Tests;

/// <summary>
/// Risolve la radice del repository risalendo da <see cref="AppContext.BaseDirectory"/> — stesso
/// pattern di <c>RepoRoot</c> (Istruttoria.Parity.Tests), duplicato qui (non condiviso fra progetti di
/// test) perché <c>CorpusRealeDeterministicoTests</c>
/// è l'unico test di questo progetto che deve caricare file reali da <c>data/</c>.
/// </summary>
internal static class RepoRootTools
{
    private static readonly Lazy<string> Percorso = new(() =>
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "rubrics")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Impossibile trovare la radice del repo risalendo da AppContext.BaseDirectory.");
    });

    public static string Trova() => Percorso.Value;

    public static string Combina(params string[] segmenti) => Path.Combine([Trova(), .. segmenti]);
}
