namespace GECO.Omni.Istruttoria;

/// <summary>Una variante del fascicolo (sostituisce l'enum <c>Platea</c> cablato di CQS). Spec §3.2.</summary>
public sealed record Variante(string Id, string Nome, bool Predefinita);

/// <summary>Documenti minimi richiesti: comuni a ogni variante + specifici per variante. Spec §3.2.</summary>
public sealed record Checklist(
    IReadOnlyList<string> Comuni,
    IReadOnlyDictionary<string, IReadOnlyList<string>> PerVariante);

/// <summary>Una regola di deduzione: se il documento/variante <paramref name="SePresente"/> è presente, deduci <paramref name="Allora"/>.</summary>
public sealed record RegolaDeduzione(string SePresente, string Allora);

/// <summary>Deduzione automatica della variante dai documenti riconosciuti. Spec §3.2.</summary>
public sealed record DeduzioneVariante(IReadOnlyList<RegolaDeduzione> Regole, string Predefinita);

/// <summary>Un controllo formale deterministico (es. checksum codice fiscale/IBAN). Spec §3.2.</summary>
public sealed record ValidatoreFormale(string Campo, string Tipo, string Gravita);

/// <summary>
/// Vocabolario chiuso di <c>validatori[].tipo</c> (spec §3.2, consumato da
/// <see cref="ValidatoriFormali.Valida"/>). Prima di Tappa 1.4 (`ORDINE-LAVORO-PRODOTTO-CQS.md`) non
/// esisteva nessuna classe di questo genere: i tre valori vivevano come stringhe magiche inline in
/// <c>ValidatoriFormali</c>, non validate da nessuna regola V, e un valore sconosciuto (es.
/// <c>codice-fiscale</c> invece di <c>codice-fiscale-it</c>) disattivava il controllo in silenzio.
/// </summary>
public static class TipoValidatoreValori
{
    /// <summary>Checksum reale del codice fiscale italiano (algoritmo ufficiale pari/dispari).</summary>
    public const string CodiceFiscaleIt = "codice-fiscale-it";
    /// <summary>Checksum reale IBAN (ISO 7064 MOD 97-10).</summary>
    public const string Iban = "iban";
    /// <summary>Checksum reale della partita IVA italiana.</summary>
    public const string PartitaIvaIt = "partita-iva-it";

    /// <summary>L'insieme completo dei tipi di validatore formale ammessi.</summary>
    public static readonly IReadOnlySet<string> Tutti = new HashSet<string> { CodiceFiscaleIt, Iban, PartitaIvaIt };
}

/// <summary>Configurazione dello screening antiriciclaggio. Spec §3.2.</summary>
public sealed record AmlConfig(bool Attivo, string? CampoSoggetto);

/// <summary>Una domanda di sospensione (human-in-the-loop) condizionata a un'espressione. Spec §3.2.</summary>
public sealed record Fermata(string Id, string Quando, string? Domanda, string? Dopo);

/// <summary>Un nodo della pipeline UI, dichiarato per capacità invece che per indice numerico. Spec §4.4.</summary>
public sealed record PipelineNodo(string Id, string Nome, string Capacita, string? Nota);

/// <summary>Vocabolario chiuso delle capacità ammesse per un nodo di pipeline (spec §4.4). Regola V12.</summary>
public static class CapacitaValori
{
    /// <summary>Normalizza e controlla i documenti in ingresso.</summary>
    public const string Ingresso = "ingresso";
    /// <summary>Estrazione dei campi con confidenza.</summary>
    public const string Estrazione = "estrazione";
    /// <summary>Controlli formali deterministici (es. checksum CF/IBAN).</summary>
    public const string Validatori = "validatori";
    /// <summary>Riscontro cross-documento.</summary>
    public const string Confronti = "confronti";
    /// <summary>Screening antiriciclaggio.</summary>
    public const string Aml = "aml";
    /// <summary>Coerenza documentale valutata dal giudice AI.</summary>
    public const string Giudice = "giudice";
    /// <summary>Calcolo di dominio e completezza documentale.</summary>
    public const string CalcoliCompletezza = "calcoli-completezza";
    /// <summary>Esito sottoposto a decisione umana.</summary>
    public const string Decisione = "decisione";
    /// <summary>Generazione di un documento di uscita — richiede almeno un <c>output[]</c> dichiarato (regola V39).</summary>
    public const string Emissione = "emissione";

    /// <summary>L'insieme completo delle capacità ammesse (regola V12).</summary>
    public static readonly IReadOnlySet<string> Tutte = new HashSet<string>
    {
        Ingresso, Estrazione, Validatori, Confronti, Aml, Giudice, CalcoliCompletezza, Decisione, Emissione,
    };
}

/// <summary>Vocabolario chiuso delle gravità ammesse (spec §3.4). Regola V13.</summary>
public static class GravitaValori
{
    /// <summary>La pratica non avanza finché il problema non è risolto.</summary>
    public const string Bloccante = "bloccante";
    /// <summary>Segnalato ma non blocca l'avanzamento.</summary>
    public const string Attenzione = "attenzione";
    /// <summary>Solo informativo, non richiede azione.</summary>
    public const string Informativa = "informativa";

    /// <summary>L'insieme completo delle gravità ammesse (regola V13).</summary>
    public static readonly IReadOnlySet<string> Tutte = new HashSet<string>
    {
        Bloccante, Attenzione, Informativa,
    };
}

/// <summary>
/// Configurazione del giudice di coerenza documentale (AI). Spec §3.2, esteso da D1.3
///: il giudice non decide più l'esito — quello è
/// riservato ai controlli deterministici (<c>confronti[]</c>/<c>calcoli[]</c>). <see cref="Gravita"/>
/// fissa il tetto di gravità con cui i suoi rilievi possono comparire (<see cref="GravitaValori.Attenzione"/>
/// = segnalazione affiancata all'esito, <see cref="GravitaValori.Informativa"/> = solo audit) — mai
/// <see cref="GravitaValori.Bloccante"/>: regola V32 lo impedisce già al caricamento.
/// </summary>
public sealed record GiudiceConfig(string? Rubrica, bool Attivo, string Gravita = GravitaValori.Attenzione);

/// <summary>
/// Stima dichiarata (non misurata) del tempo manuale per pratica, con la sua fonte. Spec §3.2/H4.
/// <see cref="MinutiPerPraticaPolicy"/> (Punto 1, passo B, `ORDINE-LAVORO-PRODOTTO-CQS.md`, 31 agosto
/// 2026) è la manopola di policy che ha risolto <see cref="MinutiPerPratica"/> quando la definizione
/// dichiara <c>minuti_per_pratica_policy</c> invece del letterale — <c>null</c> quando è un letterale
/// diretto o quando <c>stima_manuale:</c> non è dichiarato affatto. Stesso principio di
/// <c>Confronto.TolleranzaRelativaPolicy</c>: il valore risolto è già "bakeato" in
/// <see cref="MinutiPerPratica"/>, questo campo è solo provenienza/audit.
/// </summary>
public sealed record StimaManuale(int MinutiPerPratica, string Fonte, string? MinutiPerPraticaPolicy = null);

/// <summary>Vocabolario chiuso dei livelli di attendibilità (`istruttoria-libreria-prodotti-spec.md` §4.2). Regola V25.</summary>
public static class LivelloAttendibilitaValori
{
    /// <summary>Default per ogni prodotto nuovo: nessuna fonte pubblica citata, nessuna revisione umana.</summary>
    public const string Bozza = "bozza";
    /// <summary>Almeno una fonte pubblica citata in <see cref="Attendibilita.Fonti"/>, ma non ancora rivista da un umano.</summary>
    public const string Plausibile = "plausibile";
    /// <summary>Rivista da un umano — richiede <see cref="Attendibilita.RivistoDa"/> e <see cref="Attendibilita.RivistoIl"/> valorizzati (V25).</summary>
    public const string Verificato = "verificato";

    /// <summary>L'insieme completo dei livelli ammessi (regola V25).</summary>
    public static readonly IReadOnlySet<string> Tutte = new HashSet<string> { Bozza, Plausibile, Verificato };
}

/// <summary>
/// Intestazione di attendibilità di una definizione prodotto (`istruttoria-libreria-prodotti-spec.md`
/// §4.2) — disciplina obbligatoria: un elenco documentale sbagliato mostrato a chi vive quel processo
/// ogni giorno distrugge la credibilità in trenta secondi. <see cref="Livello"/> non si nasconde: la UI
/// lo mostra sempre nel selettore prodotto e nel pannello definizione.
/// </summary>
public sealed record Attendibilita(string Livello, IReadOnlyList<string> Fonti, string? Note, string? RivistoDa, string? RivistoIl);

/// <summary>
/// La definizione di fascicolo caricata a runtime (spec §3.2) — sostituisce il dominio CQS cablato.
/// Non convalidata per costruzione: usare <c>DefinizioneValidator</c> (Istruttoria.Core) prima di
/// far girare il motore su una definizione caricata da un file arbitrario.
/// </summary>
public sealed record DefinizioneFascicolo(
    int Schema,
    string Id,
    string Nome,
    string Descrizione,
    IReadOnlyList<Variante> Varianti,
    IReadOnlyList<DocumentoDefinito> Documenti,
    Checklist Checklist,
    DeduzioneVariante? DeduzioneVariante,
    IReadOnlyList<ValidatoreFormale> Validatori,
    IReadOnlyList<Confronto> Confronti,
    IReadOnlyList<string> EsclusiDaConfrontoAutomatico,
    AmlConfig Aml,
    IReadOnlyList<CalcoloConfig> Calcoli,
    IReadOnlyList<Fermata> Fermate,
    IReadOnlyList<PipelineNodo> Pipeline,
    GiudiceConfig Giudice,
    StimaManuale StimaManuale,
    Attendibilita? Attendibilita = null,
    string Icona = "doc",
    IReadOnlyList<ConcettoCanonico> ConcettiCanonici = null!,
    IReadOnlyList<ManopolaPolicy> PolicyClienteProdotto = null!,
    IReadOnlyList<OutputConfig> Output = null!)
{
    /// <summary>
    /// Punto 3 — i concetti canonici del catalogo
    /// condiviso (<see cref="Catalogo.ConcettiCanonici"/>) usato da questa definizione, portati qui da
    /// <c>DefinizioneLoader</c>. Mai null: il default posizionale di un record non può essere
    /// un'espressione non costante, normalizzato qui nel costruttore primario così ogni consumatore
    /// vede sempre una lista, non nullable, mai un controllo null sparso nei chiamanti.
    /// </summary>
    public IReadOnlyList<ConcettoCanonico> ConcettiCanonici { get; init; } = ConcettiCanonici ?? [];

    /// <summary>
    /// Punto Policy Cliente (31 agosto 2026) — le manopole SPECIFICHE di questo prodotto (in aggiunta a
    /// quelle comuni di <see cref="Catalogo.PolicyClienteComune"/>). Stessa normalizzazione mai-null di
    /// <see cref="ConcettiCanonici"/>, stesso motivo.
    /// </summary>
    public IReadOnlyList<ManopolaPolicy> PolicyClienteProdotto { get; init; } = PolicyClienteProdotto ?? [];

    /// <summary>
    /// D4 — i documenti di uscita dichiarati
    /// (<c>output[]</c>). Stessa normalizzazione mai-null di <see cref="ConcettiCanonici"/>, stesso
    /// motivo: un default posizionale di record non può essere un'espressione non costante.
    /// </summary>
    public IReadOnlyList<OutputConfig> Output { get; init; } = Output ?? [];
}
