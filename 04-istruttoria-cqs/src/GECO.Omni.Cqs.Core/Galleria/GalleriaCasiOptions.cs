namespace GECO.Omni.Cqs.Core;

/// <summary>Opzioni di <see cref="GalleriaCasiLoader"/>.</summary>
public sealed class GalleriaCasiOptions
{
    /// <summary>
    /// Percorso del manifest del corpus realistico
    /// (<c>data/cqs-demo/corpus/realistico/cqs-corpus/manifest.json</c>, 25 fascicoli — dataset
    /// canonico unico dopo il ritiro della galleria testuale, task
    /// <c>cqs-task-consolidamento-dataset.md</c>). Relativo alla working directory del processo se
    /// non assoluto — stessa convenzione di <see cref="AmlScreeningOptions.PercorsoLista"/>.
    /// </summary>
    public string PercorsoManifest { get; init; } =
        "data/cqs-demo/corpus/realistico/cqs-corpus/manifest.json";
}
