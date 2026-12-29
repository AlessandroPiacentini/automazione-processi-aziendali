using GECO.Omni.Abstractions;
using GECO.Omni.Core;
using GECO.Omni.Cqs;
using GECO.Omni.Cqs.Core;
using GECO.Omni.Istruttoria;
using GECO.Omni.Istruttoria.Core.Motori;
using GECO.Omni.Istruttoria.Tools;
using GECO.Omni.Judge.Core;
using GECO.Omni.Judge.Rubrics;
using GECO.Omni.Memory;
using GECO.Omni.Memory.Documents.Parsers;
using GECO.Omni.Providers.OpenAi;
using GECO.Omni.Providers.OpenRouter.Extensions;
using GECO.Omni.Tools.Hil;
using GECO.Omni.Tools.Hil.Extensions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace GECO.Omni.App.IstruttoriaDemoWeb.Demo;

/// <summary>
/// Composition root per-run della demo generica — equivalente di <c>DemoRuntime</c>
/// (App.CqsDemoWeb): un <see cref="ServiceProvider"/> isolato per ogni esecuzione. Il profilo agente
/// (<see cref="AgentProfileName"/>) espone i 5 tool generici della spec (Fase 4) sempre, più
/// <c>screening_aml</c>/<c>valuta_coerenza</c>
/// **solo se** la definizione attiva ha rispettivamente <c>aml.attivo</c>/<c>giudice.attivo</c> — stesso
/// principio di V18 (un nodo di pipeline per una capacità inattiva non deve poter avanzare, qui esteso
/// al tool che lo farebbe avanzare).
/// </summary>
internal static class DemoRuntime
{
    /// <summary>Chiave DI del provider LLM realmente registrato — sempre una sola, qualunque sia <see cref="LlmProviderOptions.Provider"/> (mai due provider vivi insieme in una singola run).</summary>
    private const string LlmProviderKey = "llm";
    public const string AgentProfileName = "istruttore-generico";

    /// <summary>
    /// F2.8 (`07-roadmap-work-package.md`): il riferimento che <c>cqs.yaml</c> dichiara in
    /// <c>calcoli[0].riferimento</c> — deve combaciare esattamente con la chiave passata ad
    /// <c>AddCalcoloDominio&lt;QuotaCedibileCalcoloDominio&gt;</c> qui sotto.
    /// </summary>
    private const string RiferimentoQuotaCedibile = "GECO.Omni.Cqs.Core.QuotaCedibileCalcoloDominio, GECO.Omni.Cqs.Core";

    /// <summary>
    /// Registra **il solo** provider LLM dichiarato da <see cref="LlmProviderOptions.Provider"/>, tutti
    /// sotto la stessa chiave <see cref="LlmProviderKey"/> — nessun default silenzioso: un valore non
    /// riconosciuto lancia <see cref="NotSupportedException"/> (`docs/plans/istruttoria-generica-chiusura-limiti.md`
    /// P0/P1). Il banner di onestà (<c>Program.cs</c>) è validato contro lo stesso
    /// <see cref="LlmProviderOptions.Provider"/> — i due non possono divergere.
    /// </summary>
    private static void RegistraProviderLlm(IServiceCollection services, LlmProviderOptions llm, string apiKey)
    {
        switch (llm.Provider)
        {
            case ProviderRealiValori.OpenAiDiretto:
                services.AddOpenAiProvider(o => o.ApiKey = apiKey, providerKey: LlmProviderKey);
                break;
            case ProviderRealiValori.OpenRouter:
                services.AddOpenRouterProvider(o =>
                {
                    o.ApiKey = apiKey;
                    o.Model = llm.Model;
                    // D1.2: null di default su tutti e
                    // tre — nessun comportamento cambia finché DemoOptions non li valorizza esplicitamente
                    // per la durata di una misura di ripetibilità (mai un default permanente del prodotto).
                    o.Seed = llm.Seed;
                    o.ProviderOrder = llm.ProviderOrder;
                    o.AllowFallbacks = llm.AllowFallbacks;
                }, providerKey: LlmProviderKey);
                break;
            default:
                throw new NotSupportedException(
                    $"Provider LLM '{llm.Provider}' non supportato da questo host. Valori ammessi: " +
                    $"'{ProviderRealiValori.OpenAiDiretto}', '{ProviderRealiValori.OpenRouter}'.");
        }
    }

    public static ServiceProvider BuildServices(DemoOptions opts, string apiKey, string repoRoot, DefinizioneFascicolo definizione, PolicyClienteRisolta? policyCliente = null)
    {
        var services = new ServiceCollection();
        // Trovato indagando D1.1: questo ServiceProvider
        // è isolato per ogni run — SetMinimumLevel senza AddConsole()/un provider reale non scrive MAI
        // da nessuna parte, in nessun ambiente: ogni LogWarning/LogError di ogni tool (incluso il
        // catch-all di ValutaCoerenzaTool) è sempre stato silenzioso, anche in produzione.
        services.AddLogging(b => b.SetMinimumLevel(LogLevel.Warning).AddConsole());
        services.AddScoped<IAgenticContextProvider>(_ => new FixedTenantContextProvider(opts.TenantId));
        services.AddScoped<IDefinizioneContextProvider>(_ => new FixedDefinizioneContextProvider(definizione, policyCliente));

        RegistraProviderLlm(services, opts.Llm, apiKey);
        services.AddGecoOmniCore();

        // Stesso bug di framework noto di App.CqsDemoWeb (CLAUDE.md: AddDocumentParsers() senza
        // dispatcher CompositeDocumentParser) — cablato esplicitamente qui allo stesso modo.
        services.AddSingleton<IDocumentParser>(_ => new CompositeDocumentParser(
        [
            new PlainTextDocumentParser(),
            new MarkdownDocumentParser(),
            new HtmlDocumentParser(),
            new PdfDocumentParser(),
            new WordDocumentParser(),
        ]));

        services.AddSingleton<IPraticaGenericaStore, InMemoryPraticaGenericaStore>();
        services.AddSingleton<IRiquadroLocator, PdfPigRiquadroLocator>();
        // F2.8: registro DI (Istruttoria.Tools) al posto del dizionario costruito a mano — lo stesso
        // meccanismo che, sotto, RegistroDominioValidator verifica contro la definizione attiva.
        // F2.11, bug trovato dal vivo: QuotaCedibileCalcoloDominio dipende dall'INTERFACCIA
        // IQuotaCedibileCalculator, non dalla classe concreta — registrare solo QuotaCedibileCalculator
        // (senza l'interfaccia) fallisce la risoluzione DI con "Unable to resolve service for type
        // 'IQuotaCedibileCalculator'". Mai esercitato prima di F2.11: i test automatici di F2.8/F2.9
        // sono tutti Category!=Integration, e il test di misura reale di F2.5/F2.6 costruiva
        // QuotaCedibileCalcoloDominio con 'new', bypassando del tutto questa composition root.
        services.AddSingleton<IQuotaCedibileCalculator, QuotaCedibileCalculator>();
        services.AddCalcoloDominio<QuotaCedibileCalcoloDominio>(RiferimentoQuotaCedibile);

        // Blocco 3 (ordine di lavoro CQS, 1 settembre 2026): percorso visivo TENTATO e MISURATO, non
        // acceso — vedi docs/plans/demo-limiti-noti.md per la misura completa. Su 3 fascicoli reali
        // (data/demo_per_caso/15-bassa-qualita/*/ObisM.foto.jpg, ground truth reale): 1/3 ha prodotto
        // valori sbagliati con confidence alta dichiarata (0.8) — il difetto "sicuro e sbagliato" che
        // la regola di accensione vieta esplicitamente — 2/3 non hanno prodotto alcun campo. Il
        // percorso resta SOLO testo (SchemaGuidedDefinizioneExtractor): un'immagine continua a essere
        // rifiutata esplicitamente dal pavimento del Blocco 1, mai un'estrazione visiva inaffidabile
        // spacciata per affidabile.
        services.AddSingleton<IDefinizioneDocumentExtractor>(sp => new SchemaGuidedDefinizioneExtractor(
            definizione,
            sp.GetRequiredService<IDocumentParser>(),
            sp.GetRequiredKeyedService<IAiResponsesClient>(LlmProviderKey),
            opts.Llm.Model,
            sp.GetRequiredService<IRiquadroLocator>(),
            sp.GetService<ILogger<SchemaGuidedDefinizioneExtractor>>(),
            // F2.6: i due provider cablati qui (OpenAI diretto, OpenRouter/ChatCompletionsClient)
            // supportano entrambi lo schema JSON strict — vedi Istruttoria.Core/CLAUDE.md.
            supportaOutputStrutturato: true,
            // F2.7: soglia_confidenza_minima (policy_cliente_comune) — null/assente ricade su 0
            // (disattivata) dentro l'estrattore stesso, nessun default duplicato qui.
            policyCliente: policyCliente));

        services.AddIstruttoriaTools();
        services.AddHilTool();

        // P3: screening AML generico — registrato sempre (costo zero se non usato), il tool si
        // disabilita da solo (IsEnabled()) se aml.attivo è false, e comunque non viene aggiunto al
        // profilo agente sotto in quel caso (vedi il blocco AddAgentProfile).
        services.AddSingleton<IAmlScreeningService>(_ => new PepListAmlScreeningService(new AmlScreeningOptions
        {
            PercorsoLista = Path.Combine(repoRoot, "data", "cqs-demo", "liste", "pep-test.json"),
        }));
        services.AddSingleton<IAmlScreeningGenerico>(sp => new AmlScreeningServiceGenericoAdapter(sp.GetRequiredService<IAmlScreeningService>()));

        // P3: giudice di coerenza generico — stesso principio, IJudgeService risolto solo se
        // valuta_coerenza è effettivamente aggiunto al profilo (vedi sotto). ProviderKey allineato a
        // LlmProviderKey: il default di JudgeCoreOptions è "anthropic", va sempre allineato
        // esplicitamente.
        services.AddOmniJudgeCore(o =>
        {
            o.ProviderKey = LlmProviderKey;
            o.Model = opts.Llm.Model;
            // D1.2: trovato mancante indagando D1.1 — il
            // seed arrivava fino a OpenRouterProviderOptions/ChatCompletionsProviderOptions ma non era
            // mai stato impostato QUI su JudgeCoreOptions, quindi la prima misura D1.1 ha girato con
            // temperature=0 ma seed=null sul giudice: non un fallimento del meccanismo, un punto di
            // wiring dimenticato.
            o.Seed = opts.Llm.Seed;
        });
        services.AddFileSystemRubrics(o => o.Path = Path.Combine(repoRoot, opts.RubricsPath));

        services.AddAgentProfile(AgentProfileName, profile =>
        {
            profile.UseProvider(LlmProviderKey);
            profile.Model = opts.Llm.Model;
            profile.SystemInstructions = CostruisciSystemInstructions(definizione);
            profile.MaxTurns = 30;
            profile.AddTool<EstraiDocumentoTool>();
            profile.AddTool<VerificaCompletezzaTool>();
            profile.AddTool<ValutaConfrontiTool>();
            profile.AddTool<EseguiCalcoloTool>();
            profile.AddTool<GeneraFascicoloTool>();
            profile.AddTool<AskUserQuestionTool>();

            // P3: aggiunti solo se la definizione attiva li dichiara attivi — un tool che l'agente
            // potrebbe chiamare ma che non è mai attivo per la definizione in corso non deve nemmeno
            // comparire nella sua lista di tool disponibili (nessuna ambiguità, nessun tentativo a vuoto).
            if (definizione.Aml.Attivo)
                profile.AddTool<ScreeningAmlTool>();
            if (definizione.Giudice.Attivo)
                profile.AddTool<ValutaCoerenzaTool>();
        });

        var provider = services.BuildServiceProvider();

        // F2.8: rifiuta subito, prima di qualunque esecuzione, se la definizione attiva dichiara un
        // calcoli[].riferimento a motore csharp mai registrato qui sopra — un errore di configurazione,
        // non un errore a runtime nel mezzo di una pratica (prima di questo WP, CalcoloRunner lo
        // scopriva solo al primo calcolo eseguito).
        RegistroDominioValidator.Valida(definizione, provider.GetRequiredService<IReadOnlyDictionary<string, ICalcoloDominio>>());

        return provider;
    }

    /// <summary>
    /// Istruzioni di sistema come sequenza numerata obbligatoria — non una frase discorsiva. Un elenco
    /// puntato riduce il rischio (osservato in una run reale durante la verifica di P3,
    /// `docs/plans/istruttoria-generica-chiusura-limiti.md`) che l'agente salti un passaggio
    /// facoltativo-in-apparenza come lo screening AML quando è annegato in una frase lunga — un limite
    /// noto di affidabilità del prompt, non del meccanismo (il tool esiste, è registrato, funziona
    /// quando chiamato: verificato con run reali che raggiungono sia <c>aml</c> sia <c>coerenza</c>).
    /// Le due voci AML/giudice compaiono **solo** se le rispettive capacità sono attive per la
    /// definizione — mai un riferimento a un tool che l'agente non ha davvero a disposizione.
    /// </summary>
    private static string CostruisciSystemInstructions(DefinizioneFascicolo definizione)
    {
        var passi = new List<string> { "estrai ogni documento elencato sotto (estrai_documento, uno per volta, con esattamente quegli ID)" };
        if (definizione.Aml.Attivo)
            passi.Add("esegui SEMPRE lo screening antiriciclaggio (screening_aml) — mai saltarlo, anche se i documenti sembrano a posto");
        passi.Add("valuta i confronti tra i documenti (valuta_confronti)");
        if (definizione.Giudice.Attivo)
            passi.Add("valuta SEMPRE la coerenza documentale col giudice AI (valuta_coerenza) — mai saltarlo");
        passi.Add("verifica la completezza documentale (verifica_completezza)");
        passi.Add("esegui i calcoli di dominio dichiarati (esegui_calcolo)");
        passi.Add("prepara il fascicolo (genera_fascicolo)");
        passi.Add("fermati e chiedi approvazione umana esplicita (ask_user_question) prima di proporre la delibera — non deliberi mai da solo il credito");

        var elenco = string.Join("\n", passi.Select((p, i) => $"{i + 1}. {p}"));

        var esitiCriticiExtra = new List<string>();
        if (definizione.Aml.Attivo)
            esitiCriticiExtra.Add("screening AML positivo");
        if (definizione.Giudice.Attivo)
            esitiCriticiExtra.Add("incoerenza rilevata dal giudice");
        esitiCriticiExtra.AddRange(["confronto violato con gravità bloccante", "campo a bassa confidence",
            "pratica incompleta", "calcolo non favorevole", "documento illeggibile", "campo critico presente in un solo documento"]);

        return $"""
            Sei l'istruttore di una pratica di tipo '{definizione.Nome}'. Segui esattamente questa
            sequenza, senza saltare nessun passaggio elencato (ogni passaggio è obbligatorio, non
            opzionale, anche quando i documenti sembrano già a posto):

            {elenco}

            Fermati anche prima e chiedi approvazione umana (ask_user_question) su ogni esito critico:
            {string.Join(", ", esitiCriticiExtra)}.
            """;
    }

    /// <summary>
    /// Composition root leggero per la sola fase di caricamento (<c>POST /api/upload</c>): serve solo
    /// <see cref="IDefinizioneDocumentTypeClassifier"/> — stesso principio di
    /// <c>BuildDocumentServices</c> (App.CqsDemoWeb).
    /// </summary>
    public static ServiceProvider BuildDocumentServices(DemoOptions opts, string apiKey, DefinizioneFascicolo definizione)
    {
        var services = new ServiceCollection();
        // Trovato indagando D1.1: questo ServiceProvider
        // è isolato per ogni run — SetMinimumLevel senza AddConsole()/un provider reale non scrive MAI
        // da nessuna parte, in nessun ambiente: ogni LogWarning/LogError di ogni tool (incluso il
        // catch-all di ValutaCoerenzaTool) è sempre stato silenzioso, anche in produzione.
        services.AddLogging(b => b.SetMinimumLevel(LogLevel.Warning).AddConsole());
        RegistraProviderLlm(services, opts.Llm, apiKey);

        services.AddSingleton<IDocumentParser>(_ => new CompositeDocumentParser(
        [
            new PlainTextDocumentParser(),
            new MarkdownDocumentParser(),
            new HtmlDocumentParser(),
            new PdfDocumentParser(),
            new WordDocumentParser(),
        ]));

        services.AddSingleton<IDefinizioneDocumentTypeClassifier>(sp => new DefinizioneDocumentTypeClassifier(
            definizione,
            sp.GetRequiredService<IDocumentParser>(),
            sp.GetRequiredKeyedService<IAiResponsesClient>(LlmProviderKey),
            opts.Llm.Model));

        return services.BuildServiceProvider();
    }

    /// <summary>Risale da <see cref="AppContext.BaseDirectory"/> fino alla radice del repo (dove si trova <c>data/definizioni/</c>).</summary>
    public static string TrovaRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "data", "definizioni")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Impossibile trovare la radice del repo risalendo da AppContext.BaseDirectory.");
    }

    private sealed class FixedTenantContextProvider(string tenantId) : IAgenticContextProvider
    {
        public Task<AgenticUserContext?> GetUserContextAsync() =>
            Task.FromResult<AgenticUserContext?>(new AgenticUserContext { TenantId = tenantId });
    }

    private sealed class FixedDefinizioneContextProvider(DefinizioneFascicolo definizione, PolicyClienteRisolta? policyCliente) : IDefinizioneContextProvider
    {
        public Task<DefinizioneFascicolo> GetDefinizioneAttivaAsync(CancellationToken ct = default) => Task.FromResult(definizione);
        public Task<PolicyClienteRisolta?> GetPolicyClienteAsync(CancellationToken ct = default) => Task.FromResult(policyCliente);
    }
}
