namespace GECO.Omni.Istruttoria;

/// <summary>
/// Stato tipizzato di un campo estratto (F2.2, 22/09) — sostituisce, nel codice di decisione a valle
/// (`LiveTranslatorGenerico`, App.IstruttoriaDemoWeb), il riconoscimento del PREFISSO di
/// <see cref="CampoEstrattoGenerico.Nota"/> ("BLOCCANTE"/"Da verificare:"/"Nota:"): la <c>Nota</c>
/// resta testo libero per l'operatore, questo campo è per il codice. Vocabolario chiuso, stesso
/// principio dei vocabolari di <c>Istruttoria.Abstractions</c> (es. <c>GravitaValori</c>): un valore
/// fuori da questi quattro non è previsto, mai aggiunto senza aggiornare ogni consumatore.
/// </summary>
public enum StatoCampo
{
    /// <summary>Un valore è stato estratto ed è utilizzabile — include il caso di un validatore fallito a gravità "informativa" (nessun problema, solo una nota): vedi <see cref="CampoEstrattoGenerico.GravitaValidatore"/> per quel dettaglio.</summary>
    Presente,

    /// <summary>Nessun valore estratto per questo campo dal documento.</summary>
    Assente,

    /// <summary>Un validatore formale è fallito a gravità "attenzione" (canale Segnala di <c>InstradamentoEsito</c>): il valore resta presente ma va verificato da un operatore.</summary>
    DaVerificare,

    /// <summary>Un validatore formale è fallito a gravità "bloccante" (canale Blocca di <c>InstradamentoEsito</c>): confidence azzerata, il valore non è affidabile.</summary>
    FormatoNonValido,
}
