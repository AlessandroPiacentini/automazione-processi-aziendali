namespace GECO.Omni.Cqs;

/// <summary>Esito del controllo di completezza documentale di una pratica rispetto alla checklist della sua platea.</summary>
/// <param name="Completa">True quando nessun documento obbligatorio manca.</param>
/// <param name="Mancanti">Tipi di documento obbligatori non presenti nella pratica.</param>
/// <param name="Incoerenze">Incoerenze rilevate tra i documenti presenti (riservato a controlli futuri, es. FASE 4).</param>
/// <param name="RichiestaIntegrazioneTesto">Testo pronto da inviare al cliente/consulente per richiedere i documenti mancanti. Stringa vuota se la pratica è completa.</param>
public sealed record CompletezzaResult(
    bool Completa,
    IReadOnlyList<TipoDocumento> Mancanti,
    IReadOnlyList<string> Incoerenze,
    string RichiestaIntegrazioneTesto);
