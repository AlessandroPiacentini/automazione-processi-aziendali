namespace GECO.Omni.Cqs.Core;

/// <summary>Opzioni di <see cref="PepListAmlScreeningService"/>.</summary>
public sealed class AmlScreeningOptions
{
    /// <summary>
    /// Percorso del file JSON con la lista PEP/sanzioni fittizia del demo
    /// (<c>data/cqs-demo/liste/pep-test.json</c>). Relativo alla working directory del processo se non assoluto.
    /// </summary>
    public string PercorsoLista { get; init; } = "data/cqs-demo/liste/pep-test.json";
}
