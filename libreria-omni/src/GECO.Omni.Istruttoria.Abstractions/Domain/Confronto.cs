namespace GECO.Omni.Istruttoria;

/// <summary>
/// Un confronto cross-documento o una regola di coerenza (sostituisce <c>CrossDocumentReconciler</c>
/// cablato). Solo i campi rilevanti per <see cref="Tipo"/> sono valorizzati — l'engine (Fase 3) li
/// richiede secondo il tipo, questo record li tiene tutti opzionali salvo <see cref="Id"/>/<see cref="Nome"/>/<see cref="Tipo"/>/<see cref="Gravita"/>.
/// Spec §3.2. <see cref="Famiglia"/> (Punto 3, `ORDINE-LAVORO-PRODOTTO-CQS.md`, 31 agosto 2026): quale
/// storia racconta questo confronto quando è violato — non tutti i confronti bloccanti sono un
/// "disaccordo tra documenti" (una scadenza non compara due documenti, una quadratura interna non è un
/// disaccordo). Uno dei valori di <see cref="FamigliaConfrontoValori"/>, o <c>null</c> per il default
/// sicuro derivato da <see cref="Tipo"/> (<see cref="FamigliaConfrontoValori.DiConfronto"/>) — solo i
/// confronti che raccontano una storia diversa dal default dichiarano <c>famiglia</c> esplicitamente.
/// <see cref="ApplicaPerVariante"/> (Punto 3, `ORDINE-LAVORO-PRODOTTO-CQS.md`, 31 agosto 2026): l'UNICO
/// modo ammesso per limitare un confronto per variante — <see cref="Quando"/> non può nominare
/// <c>variante</c> (regola V35, `DefinizioneValidator`), per costruzione, non per convenzione: due modi
/// di esprimere la stessa cosa in un linguaggio di configurazione divergono col tempo. Opzionale: assente
/// (o vuoto) = il confronto vale per ogni variante, comportamento identico a prima — solo i confronti che
/// dipendono davvero dalla platea lo dichiarano, mai un obbligo per gli altri (sennò ogni confronto
/// universale del prodotto dovrebbe elencare tutte le varianti solo per dire "sì" a ognuna). Quando
/// dichiarato, deve coprire ESATTAMENTE l'insieme di <c>varianti[].id</c> — non un sottoinsieme (regola
/// V34): una variante aggiunta al prodotto senza una voce qui fa fallire il caricamento, rumorosamente,
/// non l'applicabilità del confronto in silenzio su una pratica futura.
/// <see cref="TolleranzaRelativaPolicy"/> (Punto Policy Cliente, 31 agosto 2026): l'UNICO modo ammesso
/// per sorgere <see cref="TolleranzaRelativa"/> da una manopola di Policy Cliente invece di un numero
/// fisso — il nome di una <c>ManopolaPolicy</c> dichiarata (comune o di prodotto), risolto da
/// <c>DefinizioneLoader</c> al caricamento, che ne bakea il valore finale dentro
/// <see cref="TolleranzaRelativa"/> prima che il confronto raggiunga il motore (`ConfrontoEngine`
/// resta puro, non sa che la policy esiste). Regola V36 (`DefinizioneLoader.RisolviConfronti`,
/// Istruttoria.Core — verificata sul DTO grezzo PRIMA del baking, non dentro
/// <c>DefinizioneValidator</c>, ma con lo stesso effetto: i suoi errori confluiscono nello stesso
/// <c>RisultatoCaricamento.Validazione</c> che ogni chiamante vede, il caricamento fallisce comunque):
/// per
/// <c>tipo: tolleranza</c>, ESATTAMENTE uno fra <see cref="TolleranzaRelativa"/> e
/// <see cref="TolleranzaRelativaPolicy"/> — mai entrambi, mai nessuno dei due. Il vecchio fallback
/// silenzioso <c>TolleranzaRelativa ?? 0.05</c> (`ConfrontoEngine`) è stato rimosso apposta: un
/// confronto senza tolleranza dichiarata è un errore di scrittura, non un caso da riempire — trasformare
/// il fallback in un default di policy avrebbe istituzionalizzato lo stesso difetto in una forma nuova.
/// <see cref="Gruppo"/> (Blocco 3, `docs/plans/ordine-lavoro-demo-vendibile.md`, 2 settembre 2026):
/// raggruppamento puramente di presentazione — <c>null</c> per ogni confronto che non appartiene a
/// nessun gruppo visivo (comportamento invariato). Un valore condiviso da più confronti (es.
/// <c>"requisiti-assicurativi"</c>) li fa comparire insieme in un pannello dedicato lato UI
/// (<c>App.IstruttoriaDemoWeb</c>) — <c>ConfrontoEngine</c> non lo legge mai, la valutazione resta
/// identica con o senza questo campo. Stesso principio di <see cref="Famiglia"/> (quale storia
/// raccontare), un livello più in alto (quali controlli raccontare insieme).
/// </summary>
public sealed record Confronto(
    string Id,
    string Nome,
    string Tipo,
    string? Campo,
    double? TolleranzaRelativa,
    IReadOnlyList<string>? Normalizza,
    string? Espressione,
    string? RichiediDocumento,
    string? Quando,
    string Gravita,
    string? Spiegazione,
    string? Famiglia = null,
    IReadOnlyDictionary<string, bool>? ApplicaPerVariante = null,
    string? TolleranzaRelativaPolicy = null,
    string? Gruppo = null);

/// <summary>
/// Vocabolario chiuso delle famiglie di confronto (Punto 3, `ORDINE-LAVORO-PRODOTTO-CQS.md`, 31 agosto
/// 2026) — decide il titolo che un confronto violato bloccante produce in
/// <c>LiveTranslatorGenerico.DerivaEsitoBase</c>, così "disaccordo tra documenti" smette di essere il
/// testo generico riusato per qualunque tipo di violazione (era il difetto trovato dal vivo su
/// <c>documento-identita-scaduto</c>, che non è affatto un disaccordo fra due documenti).
/// </summary>
public static class FamigliaConfrontoValori
{
    /// <summary>Due o più documenti riportano lo stesso fatto in modo diverso.</summary>
    public const string Disaccordo = "disaccordo";
    /// <summary>Un'identità aritmetica interna alla pratica non torna (es. lordo annuo vs lordo mensile × mensilità).</summary>
    public const string Quadratura = "quadratura";
    /// <summary>Un documento è scaduto, in scadenza, o datato dopo la data di istruttoria.</summary>
    public const string Scadenza = "scadenza";
    /// <summary>Un documento richiesto dal confronto non è presente nella pratica.</summary>
    public const string Presenza = "presenza";
    /// <summary>
    /// Punto 1, passo B: un campo dichiarato
    /// <c>obbligatorio</c> non è mai arrivato popolato — il DOCUMENTO che lo dichiara è presente
    /// (altrimenti sarebbe <see cref="Presenza"/>, un problema diverso), manca solo il campo. Mai
    /// dichiarabile su un <c>confronti[]</c> (nessun confronto produce questa famiglia) — riusato per il
    /// secondo produttore che passa dallo stesso meccanismo titolo/descrizione per famiglia.
    /// </summary>
    public const string CampoMancante = "campo-mancante";

    /// <summary>L'insieme completo delle famiglie ammesse.</summary>
    public static readonly IReadOnlySet<string> Tutte = new HashSet<string> { Disaccordo, Quadratura, Scadenza, Presenza, CampoMancante };

    /// <summary>Famiglia effettiva di un confronto: quella dichiarata, o il default sicuro per <see cref="TipoConfrontoValori"/>.</summary>
    public static string DiConfronto(Confronto c) => c.Famiglia ?? c.Tipo switch
    {
        TipoConfrontoValori.Presenza => Presenza,
        _ => Disaccordo,
    };
}

/// <summary>Vocabolario chiuso dei tipi di confronto ammessi (spec §3.2).</summary>
public static class TipoConfrontoValori
{
    /// <summary>Confronto numerico entro una tolleranza relativa.</summary>
    public const string Tolleranza = "tolleranza";
    /// <summary>Confronto di uguaglianza esatta (dopo normalizzazione).</summary>
    public const string Uguaglianza = "uguaglianza";
    /// <summary>Esito di una condizione espressa nel linguaggio di espressioni (spec §3.6).</summary>
    public const string Espressione = "espressione";
    /// <summary>Richiede la presenza di un documento a certe condizioni.</summary>
    public const string Presenza = "presenza";

    /// <summary>L'insieme completo dei tipi di confronto ammessi.</summary>
    public static readonly IReadOnlySet<string> Tutti = new HashSet<string>
    {
        Tolleranza, Uguaglianza, Espressione, Presenza,
    };
}

/// <summary>
/// Vocabolario chiuso dei token ammessi in <c>confronti[].normalizza</c> (spec §3.2, consumato da
/// <see cref="ConfrontoEngine"/> per <see cref="TipoConfrontoValori.Uguaglianza"/>). Prima di Tappa 1.3
/// non esisteva nessuna classe di questo genere per questo campo — i
/// due token vivevano come stringhe magiche inline in <c>ConfrontoEngine.NormalizzaUguaglianza</c>, e
/// un token sconosciuto veniva ignorato in silenzio (stesso difetto di classe di §1.3, non menzionato
/// esplicitamente dall'ordine ma trovato verificando il file).
/// </summary>
public static class NormalizzaValori
{
    /// <summary>Converte in maiuscolo prima del confronto.</summary>
    public const string Maiuscolo = "maiuscolo";
    /// <summary>Rimuove gli spazi prima del confronto.</summary>
    public const string SenzaSpazi = "senza_spazi";

    /// <summary>L'insieme completo dei token ammessi.</summary>
    public static readonly IReadOnlySet<string> Tutti = new HashSet<string> { Maiuscolo, SenzaSpazi };
}
