namespace GECO.Omni.Cqs.Core;

/// <summary>
/// Parametri di policy del calcolo quota cedibile — non tutti hanno fonte normativa primaria, vanno
/// validati con l'istituto prima del demo pensionati (Appendice B del piano; §4, §10.B del documento
/// sorgente). Non hardcodare i default come valori certi.
/// </summary>
public sealed class QuotaCedibileOptions
{
    /// <summary>
    /// Soglia minima di TFR maturato lasciata a copertura del debito residuo (solo dipendenti
    /// privati). <b>PRASSI, non legge</b> — policy commerciale interna all'istituto, indicata dal
    /// documento sorgente come "~2.000–3.000 €". <b>DA VALIDARE</b> con l'istituto reale.
    /// </summary>
    public decimal SogliaTfrMinimo { get; init; } = 2_500m;

    /// <summary>
    /// Importo minimo intangibile che deve restare al pensionato dopo la trattenuta, ancorato al
    /// trattamento minimo INPS. <b>DA VALIDARE</b> — il documento sorgente segnala esplicitamente
    /// che la cifra ufficiale non è confermata da fonte primaria (§4, §10.B).
    /// </summary>
    public decimal QuotaMinimaVitalePensionato { get; init; } = 550m;

    /// <summary>
    /// Limite cumulativo (cessioni + deleghe già in corso, frazione del netto) oltre il quale non
    /// resta capacità per una nuova operazione. <b>PRASSI, non legge</b> — verificato sulla fonte
    ///: l'art. 70 DPR 180/1950 consente il cumulo
    /// fino al 50% del netto, ma solo col consenso esplicito dell'amministrazione/datore di lavoro; il
    /// 40% è la prassi diffusa e il limite di fatto adottato in assenza di quel consenso. Da non
    /// confondere con il 20% (1/5) della rata massima di una singola nuova cessione: quello sì è un
    /// tetto di legge (art. 5 DPR 180/1950) — la differenza fra i due è esattamente ciò che questo
    /// prodotto vende, quindi va tenuta esplicita ovunque il valore compare, non solo qui.
    /// </summary>
    public decimal LimiteCumuloRelativo { get; init; } = 0.40m;
}
