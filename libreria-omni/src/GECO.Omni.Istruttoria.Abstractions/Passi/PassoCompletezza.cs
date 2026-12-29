namespace GECO.Omni.Istruttoria;

/// <summary>
/// F2.3 (22/09): servizio di passo tipizzato — confronta i documenti presenti nella pratica con la
/// checklist della sua variante (comuni ∪ per-variante). Adattatore sottile su
/// <see cref="DefinizioneCompletenessChecker"/> (Istruttoria.Abstractions, motore puro): estratto da
/// <c>VerificaCompletezzaTool</c> (Istruttoria.Tools, ora un guscio che chiama qui) perché è l'unica
/// logica di quel tool oltre a I/O sullo store/parsing argomenti — nessun comportamento cambiato.
/// </summary>
public sealed class PassoCompletezza
{
    /// <summary>Ingresso: la pratica e la definizione attiva. Risultato: <see cref="EsitoCompletezza"/> (esistente, invariato) — completa/mancanti/richiesti/presenti/inattesi/testo pronto per la richiesta di integrazione.</summary>
    public EsitoCompletezza Esegui(PraticaGenerica pratica, DefinizioneFascicolo definizione)
    {
        var documentiPresenti = pratica.Documenti.Select(d => d.TipoDocumentoId).ToList();
        return new DefinizioneCompletenessChecker(definizione).Verifica(documentiPresenti, pratica.Variante);
    }
}
