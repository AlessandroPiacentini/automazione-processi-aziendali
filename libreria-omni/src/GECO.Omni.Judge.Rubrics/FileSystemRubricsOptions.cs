namespace GECO.Omni.Judge.Rubrics;

/// <summary>Configurazione di <see cref="FileSystemRubricProvider"/> (sezione <c>GECOOmniJudge:Rubrics</c>).</summary>
public sealed class FileSystemRubricsOptions
{
    /// <summary>
    /// Directory radice delle rubriche, layout <c>{Path}/{rubricId}/{version}.json</c>.
    /// Percorso assoluto, oppure relativo alla directory di lavoro corrente.
    /// </summary>
    public string Path { get; set; } = "rubrics";
}
