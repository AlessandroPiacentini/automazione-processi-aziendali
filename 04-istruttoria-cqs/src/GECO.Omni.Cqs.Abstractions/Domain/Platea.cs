namespace GECO.Omni.Cqs;

/// <summary>
/// Le tre platee della Cessione del Quinto (CQS), ciascuna con una coda gestionale, documenti e
/// garanzie diverse (§2 del documento sorgente): cambia chi garantisce la trattenuta (l'ATC —
/// Amministrazione Terza Ceduta), come si ottiene la quota cedibile e quali documenti circolano.
/// </summary>
public enum Platea
{
    /// <summary>Datore di lavoro privato come ATC. Garanzia accessoria: TFR maturato vincolato.</summary>
    DipendentePrivato,

    /// <summary>Amministrazione pubblica / MEF via NoiPA come ATC. Nessun vincolo TFR (garanzia: stabilità del rapporto pubblico).</summary>
    DipendentePubblicoNoiPA,

    /// <summary>INPS come ATC. Nessun TFR; quota minima vitale intangibile a tutela del pensionato.</summary>
    PensionatoInps,
}
