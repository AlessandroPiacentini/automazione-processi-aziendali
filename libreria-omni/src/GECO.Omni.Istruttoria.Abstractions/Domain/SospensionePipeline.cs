namespace GECO.Omni.Istruttoria;

/// <summary>
/// Punto unico che decide se un
/// esito PUÒ autorizzare un tool a richiedere la sospensione della pipeline all'orchestratore
/// (<c>ToolDispatchResult.RequestsSuspension</c>). Regola di prodotto: SOLO un esito bloccante — o un
/// suo equivalente dichiarato esplicitamente come tale (Punto 0: un disaccordo su campo critico si
/// comporta come un confronto violato bloccante, per disegno, non per approssimazione) — autorizza.
/// MAI attenzione, informativa, o una circostanza come "fonte unica".
///
/// Trovato verificando la race del dispatch parallelo (Strato 3, 31 agosto 2026): sia
/// <c>ValutaConfrontiTool</c> (autorizzava anche su "fonte unica" — D1.3 l'ha declassata a
/// informazione, non un difetto) sia <c>ValutaCoerenzaTool</c> (autorizzava su QUALUNQUE rilievo del
/// giudice, anche solo <c>attenzione</c> — D1.3 ha tolto al giudice il potere di decidere l'esito, ma
/// non quello di fermare la pipeline che porta all'esito) violavano questa regola. È la TERZA
/// ricaduta di D1.3 scoperta in questa sessione: D1.3 ha cambiato COSA SIGNIFICANO alcuni segnali
/// senza propagare il cambiamento a CHI PUÒ FERMARE LA PIPELINE. Fermare una pratica buona per
/// un'informazione è lo stesso errore di bloccarne l'ESITO per un'informazione, solo un livello più
/// in basso — al giudice abbiamo tolto il voto e lasciato il freno a mano.
///
/// Verificato dai test comportamentali di ciascun tool (`ValutaConfrontiToolTests`/
/// `ValutaCoerenzaToolTests`), non solo dalla lettura di questo commento: un tool che calcola la
/// propria combinazione booleana invece di passare da qui può sempre sbagliare di nuovo — i test
/// verificano il comportamento, non la disciplina di chi scrive il prossimo tool.
/// </summary>
public static class SospensionePipeline
{
    /// <summary>Vero solo se la gravità è bloccante — l'unica che autorizza da sola una richiesta di sospensione.</summary>
    public static bool DaGravita(string gravita) => gravita == GravitaValori.Bloccante;
}
