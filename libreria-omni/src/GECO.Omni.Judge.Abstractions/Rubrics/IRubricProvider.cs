namespace GECO.Omni.Judge;

/// <summary>
/// Porta per il caricamento delle rubriche. Implementazioni concrete nel pacchetto
/// <c>GECO.Omni.Judge.Rubrics</c> (es. <c>FileSystemRubricProvider</c>).
/// </summary>
public interface IRubricProvider
{
    /// <summary>
    /// Carica una rubrica per id e versione. Se <paramref name="version"/> è null, restituisce
    /// la versione semver più alta disponibile. Restituisce null se la rubrica non esiste.
    /// </summary>
    Task<Rubric?> GetAsync(string rubricId, string? version = null, CancellationToken ct = default);

    /// <summary>Elenca tutte le rubriche disponibili, in forma sintetica.</summary>
    Task<IReadOnlyList<RubricSummary>> ListAsync(CancellationToken ct = default);
}
