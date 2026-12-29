namespace GECO.Omni.Judge;

/// <summary>
/// Specifica dichiarativa di quali evidenze servono per un giudizio, tipicamente derivata
/// da <c>Rubric.DefaultEvidence</c> o fornita esplicitamente dal chiamante.
/// </summary>
/// <param name="Kinds">Filtro sui <see cref="Evidence.Kind"/> da raccogliere.</param>
/// <param name="Parameters">Parametri liberi per i collector, es. <c>logPath</c>, <c>timeWindow</c>, <c>probeName</c>.</param>
/// <param name="Window">Finestra temporale su cui raccogliere evidenze (usata nel monitoring).</param>
/// <param name="MaxItems">Numero massimo di evidenze da raccogliere per kind.</param>
public sealed record EvidenceRequest(
    IReadOnlyList<string> Kinds,
    IReadOnlyDictionary<string, string>? Parameters = null,
    TimeSpan? Window = null,
    int? MaxItems = null);
