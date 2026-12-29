namespace GECO.Omni.Cqs;

/// <summary>Input del calcolo della quota cedibile.</summary>
/// <param name="NettoMensile">Netto mensile del cliente (stipendio o pensione).</param>
/// <param name="DurataMesi">Durata del piano in mesi. Massimo 120 (DPR 180/1950).</param>
/// <param name="TassoAnnuoNominale">Tasso annuo nominale usato per convertire la rata in importo erogabile (es. <c>0.08m</c> per l'8%).</param>
/// <param name="TfrMaturato">TFR maturato dal cliente. Rilevante solo per <see cref="Platea.DipendentePrivato"/>; ignorato per le altre platee.</param>
/// <param name="CessioniODelegheInCorso">Rata mensile già impegnata da altre cessioni/deleghe attive.</param>
/// <param name="Platea">Platea del cliente, determina quali vincoli aggiuntivi si applicano (TFR, quota minima vitale).</param>
public sealed record QuotaCedibileRequest(
    decimal NettoMensile,
    int DurataMesi,
    decimal TassoAnnuoNominale,
    decimal TfrMaturato,
    decimal CessioniODelegheInCorso,
    Platea Platea);

/// <summary>
/// Calcolo deterministico della quota cedibile: rata massima, cumulo con cessioni/deleghe in corso,
/// importo erogabile stimato, vincolo TFR (dipendenti privati) e quota minima vitale (pensionati).
/// Nessuna dipendenza da un LLM: le regole sono fisse e verificabili (§4 del documento sorgente).
/// </summary>
public interface IQuotaCedibileCalculator
{
    /// <summary>
    /// Esegue il calcolo. Lancia <see cref="CqsDomainException"/> se <see cref="QuotaCedibileRequest.DurataMesi"/>
    /// non è in (0, 120].
    /// </summary>
    QuotaCedibileResult Calcola(QuotaCedibileRequest request);
}
