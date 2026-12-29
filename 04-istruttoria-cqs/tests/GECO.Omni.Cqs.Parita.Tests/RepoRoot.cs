using GECO.Omni.Istruttoria;
namespace GECO.Omni.Cqs.Parita.Tests;

/// <summary>
/// Risolve la radice del repository risalendo da <see cref="AppContext.BaseDirectory"/> (la working
/// directory di <c>dotnet test</c> è la cartella di output del progetto, non la radice del repo) —
/// stesso pattern di <c>CorpusRealisticoAcceptanceTests.TrovaRepoRoot</c> (App.CqsDemo.Tests).
/// </summary>
internal static class RepoRoot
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
