namespace GECO.Omni.Cqs;

/// <summary>Esito dell'assemblaggio del fascicolo di una pratica, nel formato della coda di destinazione (FASE 7).</summary>
/// <param name="PraticaId">Identificativo della pratica di origine.</param>
/// <param name="Coda">Coda gestionale di destinazione (es. <c>"privato"</c>, <c>"noipa"</c>, <c>"inps"</c>).</param>
/// <param name="ContenutoJson">Fascicolo assemblato, serializzato per l'output/report.</param>
/// <param name="DocumentiInclusi">Identificativi dei <see cref="DocumentoPratica"/> confluiti nel fascicolo.</param>
public sealed record FascicoloResult(
    string PraticaId,
    string Coda,
    string ContenutoJson,
    IReadOnlyList<string> DocumentiInclusi);
