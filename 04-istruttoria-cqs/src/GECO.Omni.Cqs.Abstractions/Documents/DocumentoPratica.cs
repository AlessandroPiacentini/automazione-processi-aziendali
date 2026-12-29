namespace GECO.Omni.Cqs;

/// <summary>Un documento caricato in una <see cref="Pratica"/>, con i campi estratti (se già elaborato).</summary>
/// <param name="Id">Identificativo univoco del documento all'interno della pratica.</param>
/// <param name="Tipo">Tipo di documento, determina lo schema di estrazione e la checklist di completezza applicabile.</param>
/// <param name="NomeFile">Nome del file originale caricato dall'utente.</param>
/// <param name="FormatoSorgente">Formato del file sorgente (es. <c>"pdf"</c>, <c>"jpg"</c>, <c>"docx"</c>).</param>
/// <param name="Campi">Campi estratti dal documento. Vuoto se non ancora elaborato.</param>
public sealed record DocumentoPratica(
    string Id,
    TipoDocumento Tipo,
    string NomeFile,
    string FormatoSorgente,
    IReadOnlyList<CampoEstratto> Campi);
