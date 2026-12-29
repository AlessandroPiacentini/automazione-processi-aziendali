namespace GECO.Omni.Cqs.Server;

/// <summary>La radice del repository, risolta una volta in <c>Program.cs</c> — evita che ogni componente che ne ha bisogno (F3.5: <c>ImprontaConfigurazione</c>) risolva di nuovo la stessa ricerca a ritroso di <c>GECO.Omni.Cqs.slnx</c>.</summary>
public sealed record RepoRootProvider(string Percorso);

/// <summary>Configurazione dell'host prodotto (sezione <c>GECOOmniServer</c>, F3.2).</summary>
public sealed class ServerOptions
{
    /// <summary>Percorso delle definizioni prodotto, relativo alla radice del repository — stessa convenzione di <c>DemoOptions.PercorsoDefinizioni</c>.</summary>
    public string PercorsoDefinizioni { get; init; } = "data/definizioni/prodotti";

    /// <summary>Percorso del catalogo condiviso dei tipi di documento.</summary>
    public string PercorsoCatalogo { get; init; } = "data/definizioni/comune/documenti.yaml";

    /// <summary>Cartella delle policy cliente.</summary>
    public string PercorsoPolicy { get; init; } = "data/policy";

    /// <summary>Provider LLM per l'estrazione reale (non usato quando il test sostituisce <c>IEstrattoreFactory</c> con l'estrattore da ground truth).</summary>
    public LlmProviderOptions Llm { get; init; } = new();

    /// <summary>Provider di database (<c>ProviderDatabaseValori</c>, Istruttoria.Persistenza: <c>sqlite</c>/<c>postgresql</c>).</summary>
    public string DbProvider { get; init; } = "sqlite";

    /// <summary>Stringa di connessione al database.</summary>
    public string DbConnectionString { get; init; } = "Data Source=geco-omni-cqs-server.db";

    /// <summary>Cartella radice dell'archivio documenti (<c>IArchivioDocumenti</c>).</summary>
    public string ArchivioDocumenti { get; init; } = "archivio-documenti";

    /// <summary>Percorso del file SQLite del registro eventi SSE per-esecuzione (Last-Event-ID).</summary>
    public string EventiEsecuzioneDb { get; init; } = "eventi-esecuzione.db";

    /// <summary>Percorso del file SQLite del registro di tracciabilità (ADR-06, <c>GECO.Omni.Audit</c>).</summary>
    public string AuditDb { get; init; } = "audit.db";

    /// <summary>Concorrenza del worker in coda (<c>ADR-10</c>) — quante istruttorie in parallelo su questo processo.</summary>
    public int ConcorrenzaWorker { get; init; } = 2;

    /// <summary>ADR-15 (F3.9): <c>AmbienteValori.Demo</c>/<c>Poc</c>/<c>Produzione</c> — governa se gli stub AML/PEP/SIC dichiarati in <see cref="Aml"/> possono registrarsi. Nessun default ottimistico: <c>Poc</c>, non <c>Demo</c> — un deployment che non dichiara l'ambiente non deve poter attivare in silenzio uno stub pensato solo per una demo.</summary>
    public string Ambiente { get; init; } = AmbienteValori.Poc;

    /// <summary>Controlli esterni dichiarati (ADR-15) — nessuno attivo di default: senza configurazione esplicita, il passo AML è sempre <c>non_eseguito</c> (mai un provider reale non dichiarato).</summary>
    public AmlEsterniOptions Aml { get; init; } = new();
}

/// <summary>Vocabolario chiuso ADR-15 — un ambiente non dichiarato o fuori da questi tre valori non è previsto, mai interpretato a occhio.</summary>
public static class AmbienteValori
{
    public const string Demo = "demo";
    public const string Poc = "poc";
    public const string Produzione = "produzione";
    public static readonly IReadOnlyList<string> Tutti = [Demo, Poc, Produzione];
}

/// <summary>
/// ADR-15: "la lista fittizia pep-test.json e StubSicLookup sono ammessi SOLO con Ambiente=Demo (avvio
/// rifiutato altrimenti)". Entrambi <c>false</c>/<c>null</c> di default — un deployment che non li
/// dichiara esplicitamente non li attiva mai, in nessun ambiente.
/// </summary>
public sealed class AmlEsterniOptions
{
    /// <summary>Attiva <c>PepListAmlScreeningService</c> (stub dimostrativo, Cqs.Core) — SOLO se <c>Ambiente=Demo</c>, altrimenti l'avvio fallisce.</summary>
    public bool PepFittiziaAttiva { get; init; }

    /// <summary>Percorso della lista PEP fittizia, relativo alla radice del repository — usato solo se <see cref="PepFittiziaAttiva"/>.</summary>
    public string PercorsoListaPep { get; init; } = "data/cqs-demo/liste/pep-test.json";

    /// <summary>Attiva <c>StubSicLookup</c> (stub dimostrativo, esito sempre favorevole, Cqs.Core) — SOLO se <c>Ambiente=Demo</c>, altrimenti l'avvio fallisce.</summary>
    public bool SicFittizioAttivo { get; init; }
}

/// <summary>Stesso schema di <c>DemoOptions.LlmProviderOptions</c> (App.IstruttoriaDemoWeb) — provider/modello/seed per l'estrazione reale.</summary>
public sealed class LlmProviderOptions
{
    public string Provider { get; init; } = ProviderRealiValori.OpenRouter;
    public string Model { get; init; } = "openai/gpt-4.1-mini";
    public long? Seed { get; init; }
    public IReadOnlyList<string>? ProviderOrder { get; init; }
    public bool? AllowFallbacks { get; init; }

    /// <summary>F3.6/blocco Onesta ("il blocco Onesta della configurazione descrive sempre il provider reale"): dove sono dichiarati i dati del cliente in transito verso il modello — mai un default ottimistico non misurato. "non dichiarata" finché non configurato esplicitamente.</summary>
    public string ResidenzaDichiarata { get; init; } = "non dichiarata";
}

/// <summary>Vocabolario chiuso dei provider LLM supportati da questo host.</summary>
public static class ProviderRealiValori
{
    public const string OpenAiDiretto = "openai-diretto";
    public const string OpenRouter = "openrouter";
    public static readonly IReadOnlyList<string> Tutti = [OpenAiDiretto, OpenRouter];
}
