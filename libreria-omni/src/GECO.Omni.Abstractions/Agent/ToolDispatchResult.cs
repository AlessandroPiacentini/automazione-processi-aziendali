namespace GECO.Omni.Abstractions;

/// <summary>
/// Esito della dispatch di una singola chiamata tool: il JSON da restituire al modello
/// più un record strutturato per il log/UI.
/// </summary>
[method: System.Text.Json.Serialization.JsonConstructor]
public sealed record ToolDispatchResult(
    string CallId,
    string OutputJson,
    ToolCallLogEntry LogEntry,
    /// <summary>
    /// Quando true, il tool ha rilevato che un suo sub-agente è rimasto sospeso in attesa
    /// di approvazione umana. L'orchestratore padre deve trattarlo come Suspend.
    /// </summary>
    bool RequestsSuspension = false,
    /// <summary>
    /// Significato solo insieme a <see cref="RequestsSuspension"/> = true: dice cosa fa
    /// <c>ResumeStreamingAsync</c> di questa chiamata dopo l'approvazione.
    /// <list type="bullet">
    ///   <item><b><c>false</c> (default): il risultato è completo.</b> Il tool ha già fatto il suo lavoro e
    ///     chiede solo che un umano lo veda prima di procedere. Alla ripresa il risultato salvato in
    ///     <see cref="AgentStateSnapshot.CompletedToolCalls"/> viene <b>riusato</b>: il tool non viene
    ///     rieseguito, gli eventi non vengono riemessi, il log non si duplica. È il caso di un tool che
    ///     segnala «da verificare» su ciò che ha appena letto o calcolato.</item>
    ///   <item><b><c>true</c>: la sospensione è ancora aperta.</b> La riesecuzione del tool alla ripresa
    ///     <i>è</i> il meccanismo che chiude la chiamata: <c>AskUserQuestionTool</c> rilegge la risposta
    ///     dallo store, <c>DelegateToAgentTool</c> riprende il figlio sospeso. Alla ripresa il tool viene
    ///     rieseguito; senza questo flag il modello riceverebbe per sempre lo stato di attesa.</item>
    /// </list>
    /// <para>
    /// <b>Regola per chi scrive un tool che sospende:</b> imposta <c>true</c> se e solo se la tua
    /// <c>ExecuteAsync</c> ha un percorso di ripresa (controlla se la chiamata è già stata chiusa altrove e,
    /// in tal caso, restituisce un esito diverso). Imposta <c>true</c> anche se il risultato dipende da uno
    /// stato che un umano può modificare <i>durante</i> la sospensione e che alla ripresa deve essere riletto:
    /// il riuso restituirebbe lo stato al momento della sospensione.
    /// </para>
    /// <para>
    /// Non cambia nulla per le chiamate sospese <i>prima</i> dell'esecuzione (decisione <c>Suspend</c> della
    /// strategia di approvazione): quelle si eseguono comunque una volta alla ripresa.
    /// </para>
    /// </summary>
    bool ReexecuteOnResume = false)
{
    /// <summary>
    /// Costruttore a 4 parametri, quello che il record aveva PRIMA di <see cref="ReexecuteOnResume"/> (F0.7).
    /// <para>
    /// Aggiungere un parametro al costruttore primario cambia la firma IL: ogni pacchetto GIA' COMPILATO contro una
    /// versione precedente e caricato con questa versione di Abstractions fallirebbe a runtime con
    /// <c>MissingMethodException</c> al primo <c>new ToolDispatchResult(...)</c> (stesso difetto di
    /// <see cref="ToolCallLogEntry"/> con <c>ProducedUntrustedContent</c>). Tutti i parametri sono obbligatori: i
    /// call site sorgente con parametri opzionali omessi continuano a risolvere senza ambiguità.
    /// </para>
    /// <para>Non rimuovere: è la compatibilità binaria con i pacchetti già pubblicati.</para>
    /// </summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    public ToolDispatchResult(string CallId, string OutputJson, ToolCallLogEntry LogEntry, bool RequestsSuspension)
        : this(CallId, OutputJson, LogEntry, RequestsSuspension, false)
    {
    }
}

/// <summary>
/// Record strutturato di una invocazione tool, usato per alimentare la UI e i log di audit.
/// </summary>
[method: System.Text.Json.Serialization.JsonConstructor]
public sealed record ToolCallLogEntry(
    string CollectionName,
    string FilterJson,
    ToolCallValidationStatus ValidationStatus,
    string? BlockReason,
    long? DocumentCount,
    long? TotalCount,
    TimeSpan? Elapsed,
    string? ErrorMessage,
    string? ResultDataJson = null,
    IReadOnlyList<IDictionary<string, object?>>? Documents = null,
    int TurnNumber = 0,
    int ColumnCount = 0,
    string ToolName = "",
    /// <summary>
    /// True quando <see cref="ToolDispatchResult.OutputJson"/> include contenuto marcato non fidato
    /// (<c>UntrustedContentPromptBuilder.Format</c>, T-00.5.1) che rientrerà nel prossimo turno del
    /// modello — segnale di provenienza per il tool-firewall (T-08.2.1): <c>AgentOrchestrator</c> lo
    /// legge per "tingere" i turni successivi come potenzialmente derivati da contenuto, non da una
    /// richiesta esplicita dell'utente. Impostato dal tool stesso (unico punto che sa davvero se ha
    /// prodotto contenuto non fidato), mai derivato da un parsing euristico dell'output altrove.
    /// </summary>
    bool ProducedUntrustedContent = false)
{
    /// <summary>
    /// Costruttore a 13 parametri, quello che il record aveva PRIMA di <see cref="ProducedUntrustedContent"/>.
    /// <para>
    /// Aggiungere un parametro al costruttore primario ha cambiato la firma IL: ogni pacchetto GIA' COMPILATO contro
    /// una versione precedente (GECO.Omni.Memory.Tools, Tools.Browser, ...) e caricato con questa versione di
    /// Abstractions falliva a runtime con <c>MissingMethodException</c> al primo <c>new ToolCallLogEntry(...)</c>
    /// — cosi' <c>recall_memory</c> era rotto in un progetto consumatore. Questo overload ripristina la firma vecchia
    /// (tutti i parametri obbligatori: i call site sorgente con parametri opzionali omessi continuano a risolvere
    /// sul costruttore primario, nessuna ambiguita').
    /// </para>
    /// <para>Non rimuovere: e' la compatibilita' binaria con i pacchetti gia' pubblicati.</para>
    /// </summary>
    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
    public ToolCallLogEntry(
        string CollectionName,
        string FilterJson,
        ToolCallValidationStatus ValidationStatus,
        string? BlockReason,
        long? DocumentCount,
        long? TotalCount,
        TimeSpan? Elapsed,
        string? ErrorMessage,
        string? ResultDataJson,
        IReadOnlyList<IDictionary<string, object?>>? Documents,
        int TurnNumber,
        int ColumnCount,
        string ToolName)
        : this(CollectionName, FilterJson, ValidationStatus, BlockReason, DocumentCount, TotalCount, Elapsed,
               ErrorMessage, ResultDataJson, Documents, TurnNumber, ColumnCount, ToolName,
               ProducedUntrustedContent: false)
    {
    }
}

public enum ToolCallValidationStatus
{
    Allowed,
    Blocked,
    ParseError,
}
