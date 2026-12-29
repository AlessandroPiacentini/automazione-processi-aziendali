namespace GECO.Omni.App.IstruttoriaDemoWeb.Demo;

/// <summary>
/// Configurazione della demo (sezione <c>GECOOmniDemo</c>) — equivalente generico di
/// <c>DemoOptions</c> (App.CqsDemoWeb). Aggiunge <see cref="DefinizioneIdPredefinita"/> (spec Fase 6:
/// la demo può girare su qualunque definizione in <c>data/definizioni/</c>, non solo CQS) e i campi
/// H3 (spec §4.8, banner di onestà — predisposti in Fase 6, mostrato in Fase 9).
/// </summary>
public sealed class DemoOptions
{
    public BrandingOptions Branding { get; init; } = new();

    /// <summary>
    /// Percorso delle definizioni prodotto (<c>data/definizioni/prodotti/*.yaml</c>), relativo alla
    /// radice del repo. Spostato da <c>data/definizioni/</c> in Fase A di
    /// `docs/plans/istruttoria-libreria-prodotti-spec.md`: <see cref="FileSystemDefinizioneStore"/>
    /// continua a scansionare in modo non ricorsivo, quindi il catalogo condiviso
    /// (<see cref="PercorsoCatalogo"/>) deve vivere fuori da questa cartella.
    /// </summary>
    public string PercorsoDefinizioni { get; init; } = "data/definizioni/prodotti";

    /// <summary>
    /// Percorso del catalogo condiviso,
    /// relativo alla radice del repo — contro cui ogni definizione prodotto risolve <c>usa:</c>. Un
    /// file assente non è un errore: le definizioni senza voci <c>usa:</c> restano utilizzabili.
    /// </summary>
    public string PercorsoCatalogo { get; init; } = "data/definizioni/comune/documenti.yaml";

    /// <summary>
    /// Punto Policy Cliente. Cartella dei
    /// file di policy del cliente, relativa alla radice del repo — un file per prodotto,
    /// <c>&lt;percorsoPolicy&gt;/&lt;nomefile-prodotto&gt;.yaml</c> (stessa convenzione filename-come-id
    /// già in uso da <see cref="FileSystemDefinizioneStore"/> per l'id di fallback). Cartella o file
    /// assente non è un errore: solo i prodotti che dichiarano davvero un <c>tolleranza_relativa_policy</c>
    /// senza una policy risolvibile falliscono il caricamento (V37) — mai un default silenzioso.
    /// </summary>
    public string PercorsoPolicy { get; init; } = "data/policy";

    /// <summary>La definizione attiva all'avvio del processo — corregibile per sessione via <c>POST /api/definizioni/attiva</c> (Fase 7).</summary>
    public string DefinizioneIdPredefinita { get; init; } = "cqs";

    /// <summary>
    /// Percorso del corpus di esempi per ciascuna definizione (<c>GET /api/esempi</c>), relativo alla
    /// radice del repo. Di default la definizione <c>cqs</c> riusa <c>data/demo_per_caso</c> (771 file
    /// già tracciati da git, corpus esistente di <c>App.CqsDemoWeb</c> — non duplicato):
    /// <see cref="EsempiCatalogo"/> traduce lo schema legacy (<c>tipo</c> PascalCase, <c>platea</c>
    /// nome breve) allo schema generico al volo. Una nuova definizione (es. Fase 8,
    /// <c>prestito-personale</c>) usa uno schema nativo (<c>documento_id</c>, <c>variante</c>) nel suo
    /// percorso dedicato — vedi il <c>CLAUDE.md</c> di questo progetto per il dettaglio dei due schemi.
    /// </summary>
    public IReadOnlyDictionary<string, string> PercorsoEsempiPerDefinizione { get; init; } =
        new Dictionary<string, string> { ["cqs"] = "data/demo_per_caso" };

    /// <summary>Tenant fisso della demo — nessuna autenticazione, un solo tenant per tutte le sessioni.</summary>
    public string TenantId { get; init; } = "tenant-demo-geco-omni";

    /// <summary>Percorso delle rubriche Judge (<c>giudice.rubrica</c> delle definizioni), relativo alla radice del repo — P3, `docs/plans/istruttoria-generica-chiusura-limiti.md`.</summary>
    public string RubricsPath { get; init; } = "rubrics";

    /// <summary>
    /// Quale provider LLM <see cref="Demo.DemoRuntime"/> registra davvero, e con quale modello — unica
    /// fonte di verità sul deployment reale:
    /// il banner di onestà (<see cref="Onesta"/>) è validato contro **questo** valore all'avvio, mai il
    /// contrario, così i due non possono divergere.
    /// </summary>
    public LlmProviderOptions Llm { get; init; } = new();

    /// <summary>Banner di onestà fisso (spec H3, §4.8) — modello, regione, zero-retention.</summary>
    public HonestyBannerOptions Onesta { get; init; } = new();

    /// <summary>
    /// Chiave condivisa richiesta dall'header <c>X-Admin-Key</c> su <c>POST /api/definizioni/salva</c>
    /// (`ORDINE-LAVORO-PRODOTTO-CQS.md`, Tappa 0: l'endpoint scrive su disco senza alcuna autenticazione
    /// oggi). Mai in <c>appsettings.json</c> tracciato — solo user-secrets o variabile d'ambiente. Vuota
    /// di default e l'endpoint si comporta **fail-closed**: nessuna chiave configurata rifiuta sempre la
    /// richiesta, non lascia passare per assenza di configurazione.
    /// </summary>
    public string AdminApiKey { get; init; } = "";

    /// <summary>
    /// Punto 2: fuso orario civile
    /// usato per derivare <c>PraticaGenerica.DataIstruttoria</c> da <see cref="TimeProvider"/>
    /// (<see cref="CalcolatoreDataIstruttoria.Adesso"/>) — un id valido per
    /// <see cref="TimeZoneInfo.FindSystemTimeZoneById(string)"/>. Configurazione, non una costante:
    /// <c>DateOnly.FromDateTime(DateTime.UtcNow)</c> sbaglierebbe la data civile nelle ore fra
    /// mezzanotte locale e mezzanotte UTC (es. 00:30 del 1° settembre a Roma è ancora 31 agosto in UTC)
    /// — un giorno di scarto su una scadenza di pochi giorni è la differenza fra valido e scaduto. Un
    /// domani questo prodotto può girare per un istituto fuori dall'Italia: il fuso non va cablato.
    /// </summary>
    public string FusoOrarioIstruttoria { get; init; } = "Europe/Rome";

    /// <summary>
    /// F2.11 (`07-roadmap-work-package.md`): la demo gira sul motore deterministico
    /// (<c>GECO.Omni.Istruttoria.Core.Orchestrazione.OrchestratoreIstruttoria</c>, F2.5) invece che sul
    /// flusso ad agente (<c>AgentOrchestrator</c> + i 7 <c>IAgentTool</c>). <c>true</c> di default —
    /// il flusso ad agente resta disponibile impostando questo a <c>false</c>, un periodo di sicurezza
    /// (rollback di configurazione, non di codice) prima che quel percorso venga rimosso. Con
    /// l'orchestratore, alcuni eventi SSE della UI ricca (<c>doc</c>/<c>checklist</c>/<c>calcolo</c>/
    /// <c>audit</c>/<c>requisiti_assicurativi</c>) non sono ancora emessi — dichiarato, non un difetto:
    /// <c>mode</c>/<c>stage</c>/<c>outcome</c> restano identici in entrambi i percorsi.
    /// </summary>
    public bool UsaOrchestratoreDeterministico { get; init; } = true;
}

public sealed class BrandingOptions
{
    public string ProductName { get; init; } = "GECO.Omni";
    public string ProductTagline { get; init; } = "Mediazione creditizia";
}

/// <summary>
/// Il provider LLM realmente wired da <see cref="Demo.DemoRuntime"/> (spec P0/P1,
/// `docs/plans/istruttoria-generica-chiusura-limiti.md`). <see cref="Provider"/> è uno dei valori di
/// <see cref="ProviderRealiValori"/> — <see cref="Demo.DemoRuntime.BuildServices"/> lancia
/// <see cref="NotSupportedException"/> per qualunque altro valore, non sceglie un default silenzioso.
/// <see cref="Model"/> è nel formato atteso dal provider scelto (es. <c>gpt-4.1-mini</c> per OpenAI
/// diretto, <c>openai/gpt-4.1-mini</c> per OpenRouter — <c>{provider}/{modello}</c>).
/// </summary>
public sealed class LlmProviderOptions
{
    public string Provider { get; init; } = ProviderRealiValori.OpenRouter;
    public string Model { get; init; } = "openai/gpt-4.1-mini";

    /// <summary>
    /// D1.2 — sampling seed, best-effort (non un
    /// determinismo garantito, nemmeno insieme a temperature 0: cambia il backend a valle, cambia
    /// l'output, per contratto). <c>null</c> = nessun seed inviato (comportamento invariato).
    /// <b>Correzione 2026-08-28 (nota utente)</b>: NON è un artefatto di misura da rimuovere dopo D1.1 —
    /// se il prodotto vende riproducibilità, impostarlo è policy permanente insieme ad
    /// <see cref="AllowFallbacks"/>. Resta comunque best-effort: vedi sopra.
    /// </summary>
    public long? Seed { get; init; }

    /// <summary>
    /// D1.2 — solo per OpenRouter: ordine di preferenza dei provider a valle (es. <c>["openai"]</c>).
    /// <c>null</c> = comportamento di default di OpenRouter (nessun pinning).
    /// <b>Correzione 2026-08-28 (nota utente)</b>: a differenza di <see cref="Seed"/>/
    /// <see cref="AllowFallbacks"/>, questo resta provvisorio — in prospettiva è una scelta del
    /// CLIENTE (istituto/mediatore), non del prodotto, quindi appartiene al livello di configurazione
    /// policy insieme a modello e regione (nota di architettura D1.2, non ancora implementata), non a
    /// un default fisso qui.
    /// </summary>
    public IReadOnlyList<string>? ProviderOrder { get; init; }

    /// <summary>
    /// D1.2 — <c>false</c> rifiuta la richiesta invece di instradarla silenziosamente altrove quando il
    /// provider preferito non è disponibile.
    /// <b>Correzione 2026-08-28 (nota utente)</b>: policy permanente insieme a <see cref="Seed"/> se il
    /// prodotto vende riproducibilità — un fallback silenzioso a un backend diverso è esattamente la
    /// varianza che la riproducibilità promessa a un revisore non può permettersi, non solo un
    /// accorgimento per la durata di una misura.
    /// </summary>
    public bool? AllowFallbacks { get; init; }
}

/// <summary>
/// Contenuto del banner fisso H3 (spec §4.8): «Fascicolo campione anonimizzato · modello {nome} ·
/// {regione} · zero-retention {sì/no}». <b>Ogni valore qui deve essere vero per il deployment
/// realmente in uso</b> — il banner è pensato per essere letto da un responsabile compliance/DPO
/// durante una call: una dichiarazione falsa su dove vanno i dati è inaccettabile (spec H3/H4,
/// `docs/plans/istruttoria-generica-chiusura-limiti.md` P0). <see cref="ZeroRetention"/> è <c>false</c>
/// di default perché nessuna Zero Data Retention è verificata/documentata sull'account in uso — va
/// impostata a <c>true</c> solo se esiste un accordo contrattuale reale, non "di default ottimistico".
/// </summary>
public sealed class HonestyBannerOptions
{
    /// <summary>
    /// Il provider che il banner dichiara — <b>confrontato strutturalmente</b> (mai un pattern-match
    /// su testo libero: una frase onesta come "nessun accordo Azure OpenAI" contiene la parola
    /// "Azure" proprio per negarlo, e un controllo per sottostringa la scambierebbe per
    /// un'affermazione — bug trovato e corretto in questa stessa verifica) contro
    /// <see cref="LlmProviderOptions.Provider"/> all'avvio (<c>Program.cs</c>): se i due divergono,
    /// l'app non parte. Stesso vocabolario di <see cref="LlmProviderOptions.Provider"/>.
    /// </summary>
    public string ProviderReale { get; init; } = ProviderRealiValori.OpenRouter;

    public string Regione { get; init; } = "OpenRouter (proxy verso più provider LLM) — nessuna garanzia di residenza dati in UE, zero-retention non verificata su questo account";
    public bool ZeroRetention { get; init; } = false;
}

/// <summary>Vocabolario chiuso dei provider LLM realmente supportati da <see cref="Demo.DemoRuntime"/>.</summary>
public static class ProviderRealiValori
{
    /// <summary>OpenAI diretto (<c>api.openai.com</c>, SDK OpenAI senza <c>BaseUrl</c> custom).</summary>
    public const string OpenAiDiretto = "openai-diretto";

    /// <summary>OpenRouter (<c>openrouter.ai</c>, proxy Chat Completions verso più provider).</summary>
    public const string OpenRouter = "openrouter";

    /// <summary>Non implementato in questo host — nessun codice registra Azure OpenAI (vedi <see cref="Demo.DemoRuntime"/>). Elencato solo perché il banner deve poter essere respinto se qualcuno lo dichiara per errore.</summary>
    public const string AzureOpenAi = "azure-openai";
}
