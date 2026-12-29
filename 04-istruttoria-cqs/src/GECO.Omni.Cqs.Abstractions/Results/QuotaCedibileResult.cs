namespace GECO.Omni.Cqs;

/// <summary>Esito del calcolo deterministico della quota cedibile, con ogni passaggio ispezionabile.</summary>
/// <param name="RataMassima">Rata massima per la nuova cessione: 1/5 (20%) del netto mensile (DPR 180/1950).</param>
/// <param name="ImportoErogabileStimato">Importo erogabile stimato, dopo l'applicazione del vincolo TFR e/o della quota minima vitale.</param>
/// <param name="QuotaGiaImpegnata">Quota già impegnata da altre cessioni/deleghe in corso.</param>
/// <param name="QuotaResidua">Quota residua disponibile per questa cessione, entro il limite cumulativo del 2/5 (40%).</param>
/// <param name="VincoloTfrAttivo">True quando il vincolo TFR (solo dipendenti privati) ha effettivamente ridotto l'erogabile.</param>
/// <param name="TfrMinimoResiduo">
/// Margine tra il TFR maturato e la soglia minima di copertura richiesta (positivo = margine libero,
/// negativo = deficit che ha attivato il taglio). Null per le platee a cui il vincolo TFR non si
/// applica (pubblico/NoiPA, pensionati — vedi §2 del documento sorgente).
/// </param>
/// <param name="Passaggi">Traccia passo-passo del calcolo (netto → rata max → coefficiente → erogabile → tagli).</param>
/// <param name="Motivazioni">Motivazioni testuali di eventuali blocchi o riduzioni applicate.</param>
public sealed record QuotaCedibileResult(
    decimal RataMassima,
    decimal ImportoErogabileStimato,
    decimal QuotaGiaImpegnata,
    decimal QuotaResidua,
    bool VincoloTfrAttivo,
    decimal? TfrMinimoResiduo,
    IReadOnlyList<PassaggioCalcolo> Passaggi,
    IReadOnlyList<string> Motivazioni);
