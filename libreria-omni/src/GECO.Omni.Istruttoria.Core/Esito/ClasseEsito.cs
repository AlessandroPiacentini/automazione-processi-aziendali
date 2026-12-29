namespace GECO.Omni.Istruttoria.Core.Esito;

/// <summary>
/// F2.4 (22/09): la classe di un <see cref="EsitoIstruttoria"/> — vocabolario chiuso a 3 valori, mai una
/// stringa libera ("green"/"amber"/"red" nel demo, mappata dall'host). <b>ADR-13/V-01</b>: nessun valore
/// qui equivale a una decisione sulla persona ("approvata"/"respinta") — il sistema propone, decide
/// sempre un operatore (vedi <c>Test_di_architettura</c> in <c>Istruttoria.Core.Tests</c>).
/// </summary>
public enum ClasseEsito
{
    /// <summary>Nessun problema bloccante o sospensivo rilevato — proposta pronta per la firma di un operatore.</summary>
    Verde,

    /// <summary>Sospeso per una circostanza che richiede una decisione umana, non un difetto (es. documento da ricaricare, integrazione richiesta, match AML).</summary>
    Ambra,

    /// <summary>Un problema deterministico blocca la pratica (formato non valido, disaccordo, calcolo sfavorevole, controllo mai concluso).</summary>
    Rosso,
}
