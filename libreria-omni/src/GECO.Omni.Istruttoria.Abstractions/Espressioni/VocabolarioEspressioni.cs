namespace GECO.Omni.Istruttoria;

/// <summary>
/// Il vocabolario chiuso del linguaggio di espressioni (spec §3.6) — condiviso fra
/// <c>DefinizioneValidator</c> (regola V9, a tempo di caricamento della definizione) e
/// <see cref="Parser"/>/<see cref="Valutatore"/> (a tempo di esecuzione), così le due verifiche non
/// possono divergere.
/// </summary>
public static class VocabolarioEspressioni
{
    /// <summary>Le uniche funzioni chiamabili in un'espressione. Nessuna chiamata a un nome fuori da questo insieme raggiunge mai l'esecuzione.</summary>
    public static readonly IReadOnlySet<string> FunzioniAmmesse = new HashSet<string>
    {
        "min", "max", "abs", "round", "presente", "assente", "conta", "scostamento",
    };

    /// <summary>Le variabili di contesto risolte dal motore, non da un campo di documento.</summary>
    public static readonly IReadOnlySet<string> VariabiliContesto = new HashSet<string>
    {
        "min_confidenza", "n_documenti", "variante", "campo_critico_senza_corroborazione",
        // D1.3: campi derivati, mai estratti da un
        // documento — calcolati da ConsolidamentoPratica.CampiDerivati da DataAssunzione/
        // PeriodoCompetenza/NumeroMensilita. Assenti (non zero) quando non calcolabili.
        "AnniServizio", "NumeroMensilitaEffettive",
        // Punto 2: "MargineSicurezzaGiorniScadenza" è
        // già un campo derivato (policy Livello 2, PROVVISORIO — vedi ConsolidamentoPratica). Registrato
        // qui per costruzione, come gli altri due sopra. "DataIstruttoria" è registrato ORA (il
        // vocabolario è una dichiarazione innocua — un identificatore non ancora risolto da nessun
        // valore reale resta Valore.Indeterminato, mai un errore) ma NON è ancora prodotto da
        // ContestoEspressioni: è un dato di PraticaGenerica, non ancora aggiunto al record — proposta in
        // attesa di conferma prima di implementarlo (vedi il piano). Finché non lo è, ogni confronto che
        // lo usa resta correttamente "indeterminato" su tutto il corpus — inerte, non rotto.
        "DataIstruttoria", "MargineSicurezzaGiorniScadenza",
        // Punto Policy Cliente: soglie prima
        // letterali dentro la stringa di espressione, ora nomi risolti da ConsolidamentoPratica dalla
        // policy in vigore — stesso principio di MargineSicurezzaGiorniScadenza sopra, generalizzato.
        "SogliaCoerenzaRedditoPensione", "FattoreTfrPlausibile", "SogliaConfidenzaMinima",
        // D4: identificatori usati in
        // output[].campi (regola V42, Istruttoria.Core) per rapportino-fattura.yaml — popolati
        // dall'orchestratore host (fase 4), non da ConsolidamentoPratica.AggiungiCampiDerivati (quella
        // funzione resta specifica ai derivati CQS). ClienteRisolto/RigheFattura sono stringhe JSON
        // (§7 dell'ordine di lavoro: IGeneratoreDocumento riceve solo Valore scalari, mai un oggetto) —
        // dentro un'espressione risolverebbero a Indeterminato, innocuo, nessun consumatore le usa lì.
        "ClienteRisolto", "RigheFattura", "Imponibile", "AliquotaIva", "Iva", "Totale",
    };

    /// <summary>Identificatori lessicalmente tali ma semanticamente letterali (<c>true</c>/<c>false</c>/<c>null</c>).</summary>
    public static readonly IReadOnlySet<string> LetteraliRiservati = new HashSet<string> { "true", "false", "null" };
}
