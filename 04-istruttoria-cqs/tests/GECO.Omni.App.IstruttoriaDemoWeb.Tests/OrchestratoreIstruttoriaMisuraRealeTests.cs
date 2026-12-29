using System.Text.Json;
using GECO.Omni.Abstractions;
using GECO.Omni.App.IstruttoriaDemoWeb.Demo;
using GECO.Omni.Cqs;
using GECO.Omni.Cqs.Core;
using GECO.Omni.Istruttoria;
using GECO.Omni.Istruttoria.Core.Definizioni;
using GECO.Omni.Istruttoria.Core.Esito;
using GECO.Omni.Istruttoria.Core.Motori;
using GECO.Omni.Istruttoria.Core.Orchestrazione;
using GECO.Omni.Judge;
using GECO.Omni.Judge.Core;
using GECO.Omni.Judge.Rubrics;
using GECO.Omni.Memory;
using GECO.Omni.Memory.Documents.Parsers;
using GECO.Omni.Providers.OpenRouter.Extensions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace GECO.Omni.App.IstruttoriaDemoWeb.Tests;

/// <summary>
/// F2.5, criteri 2/3/4 col MODELLO REALE — punto di controllo richiesto esplicitamente (22/09 sera),
/// non facoltativo ("manuale" vuol dire lanciato a mano, non saltato). Stessa metodologia esatta di
/// F0.5/F0.6/F0.7/F1.8 (43 fascicoli, passata 1; 7 casi della regia ripetuti altre 2 volte, passate 2-3;
/// 57 esecuzioni totali) ma attraverso <see cref="OrchestratoreIstruttoria"/> invece del flusso ad
/// agente — stesso corpus, stesso provider/modello/seed/pinning di <c>DemoRuntime.BuildServices</c>
/// (<c>openrouter / openai/gpt-4.1-mini</c>, seed 20260828, <c>provider.order=["openai"]</c>,
/// <c>allow_fallbacks=false</c>), estrazione + classificazione REALI (nessun <c>DocumentoId</c>
/// pre-risolto — a differenza di <see cref="OrchestratoreIstruttoriaParitaTests"/>, che usa la ground
/// truth apposta per saltare l'LLM), AML e giudice cablati come nella demo.
///
/// Non un <c>[Fact]</c> per fascicolo (eviterebbe il parallelismo di xUnit e romperebbe la sequenza
/// pianificata identica agli script Python precedenti): un solo <c>[Fact]</c> che pilota tutte le 57
/// esecuzioni in sequenza, scrive un parziale a ogni passo (mai perdere lavoro su un errore a metà) e
/// il risultato finale in <c>strumenti-temp\esiti-F2.5-reale.json</c>, stessa forma leggibile delle
/// baseline precedenti.
/// </summary>
[Trait("Category", "Integration")]
public class OrchestratoreIstruttoriaMisuraRealeTests
{
    private const string Modello = "openai/gpt-4.1-mini";
    private const long Seed = 20260828;
    private const string TenantId = "tenant-misura-f25-reale";

    private static readonly string[] Regia =
    [
        "281-privato-incoerenza-datore-piazzi", "283-privato-incoerenza-anzianita-tfr-govoni", "285-privato-doc-scaduto-ferrucci",
        "280-privato-iban-errato-tencalla", "84-pensionato-bassa-qualita-canali", "277-privato-part-time-antonello",
        "288-statale-doppio-quinto-cabrini",
    ];

    [Fact]
    public async Task Corsa_reale_43_fascicoli_piu_2_ripetizioni_regia_57_esecuzioni()
    {
        var apiKey = Environment.GetEnvironmentVariable("LLM_API_KEY") ?? Environment.GetEnvironmentVariable("OPENROUTER_API_KEY");
        if (string.IsNullOrEmpty(apiKey))
            return; // Nessuna chiave live disponibile in questo ambiente: no-op, non un fallimento del test (stesso principio di EstrazioneLlmRealeIntegrationTests).

        var repoRoot = RepoRoot();
        var store = new FileSystemDefinizioneStore(
            Path.Combine(repoRoot, "data", "definizioni", "prodotti"), repoRoot,
            Path.Combine(repoRoot, "data", "definizioni", "comune", "documenti.yaml"),
            Path.Combine(repoRoot, "data", "policy"));
        var definizione = await store.OttieniAsync("cqs") ?? throw new InvalidOperationException("cqs.yaml non caricabile.");
        var policy = await store.PolicyClienteAsync("cqs");

        var mappaVarianti = new Dictionary<string, string> { ["pensionato"] = "pensionato-inps", ["statale"] = "dipendente-pubblico", ["privato"] = "dipendente-privato" };
        var catalogo = new EsempiCatalogo(definizione, "data/demo_per_caso", repoRoot, mappaVarianti);
        var casi = catalogo.Ottieni();

        var calcolatori = new Dictionary<string, ICalcoloDominio>
        {
            ["GECO.Omni.Cqs.Core.QuotaCedibileCalcoloDominio, GECO.Omni.Cqs.Core"] = new QuotaCedibileCalcoloDominio(new QuotaCedibileCalculator()),
        };

        var piano = new List<(int Passata, string CasoId, string FascicoloId)>();
        foreach (var caso in casi)
            foreach (var fascicolo in caso.Fascicoli)
                piano.Add((1, caso.Id, fascicolo.Id));
        Assert.Equal(43, piano.Count);
        var casoDiFascicolo = piano.ToDictionary(p => p.FascicoloId, p => p.CasoId);
        foreach (var passata in new[] { 2, 3 })
            foreach (var f in Regia)
                piano.Add((passata, casoDiFascicolo[f], f));

        var outDir = ScratchDir();
        var partial = Path.Combine(outDir, "esiti-F2.5-reale.parziale.json");
        var final = Path.Combine(outDir, "esiti-F2.5-reale.json");

        var risultati = new List<object>();
        var inizioFinestra = DateTimeOffset.UtcNow;

        for (var n = 0; n < piano.Count; n++)
        {
            var (passata, casoId, fascicoloId) = piano[n];
            var caso = casi.First(c => c.Id == casoId);
            var fascicolo = caso.Fascicoli.First(f => f.Id == fascicoloId);

            var contatore = new ContatoreChiamate();
            await using var services = CostruisciServizi(definizione, repoRoot, apiKey, contatore);
            var orchestratore = new OrchestratoreIstruttoria(
                services.GetRequiredService<IDefinizioneDocumentExtractor>(),
                services.GetRequiredService<IDefinizioneDocumentTypeClassifier>(),
                services.GetRequiredService<IAmlScreeningGenerico>(),
                services.GetRequiredService<IJudgeService>(),
                new OpzioniOrchestratore());

            var documenti = fascicolo.Documenti
                .Select(d => new IngressoDocumento(DocumentoId: null, d.NomeFile, () => File.OpenRead(d.PercorsoAssoluto)))
                .ToList();

            var t0 = DateTimeOffset.UtcNow;
            IstruttoriaConclusa? conclusa = null;
            string? erroreEsecuzione = null;
            var erroriTecnici = new List<string>();
            try
            {
                await foreach (var evento in orchestratore.EseguiAsync(
                    definizione, fascicolo.Id, TenantId, fascicolo.Variante, fascicolo.DataIstruttoria,
                    documenti, policy, calcolatori, amlClienteId: fascicolo.Id))
                {
                    if (evento is ErroreTecnico et)
                        erroriTecnici.Add($"{et.Capacita}: {et.Causa}");
                    if (evento is IstruttoriaConclusa c)
                        conclusa = c;
                }
            }
            catch (Exception ex)
            {
                erroreEsecuzione = ex.ToString();
            }
            var t1 = DateTimeOffset.UtcNow;

            var record = new
            {
                n = n + 1,
                passata,
                caso = casoId,
                fascicolo = fascicoloId,
                inizio_utc = t0.ToString("O"),
                fine_utc = t1.ToString("O"),
                durata_s = Math.Round((t1 - t0).TotalSeconds, 1),
                chiamate_modello = contatore.Totale,
                cls = conclusa?.Esito.Cls.ToString(),
                title = conclusa?.Esito.Title,
                reason = conclusa?.Esito.Reason,
                nodi_non_risolti = conclusa?.Stato.NodiNonRisolti,
                errori_tecnici = erroriTecnici,
                errore_esecuzione = erroreEsecuzione,
            };
            risultati.Add(record);
            File.WriteAllText(partial, JsonSerializer.Serialize(risultati, new JsonSerializerOptions { WriteIndented = true }));

            Console.WriteLine($"[{n + 1:00}/{piano.Count}] p{passata} {fascicoloId,-46} chiamate={contatore.Totale,3} {conclusa?.Esito.Cls,-6} {conclusa?.Esito.Title} err={erroreEsecuzione is not null}");
        }

        var fineFinestra = DateTimeOffset.UtcNow;
        var output = new
        {
            meta = new
            {
                riferimento = "OrchestratoreIstruttoria (GECO.Omni.Istruttoria.Core), estrazione/classificazione/aml/giudice reali",
                modello = $"openrouter / {Modello} (seed {Seed}, provider.order=[openai], allow_fallbacks=false)",
                finestra_utc = new { inizio = inizioFinestra.ToString("O"), fine = fineFinestra.ToString("O") },
                esecuzioni = risultati.Count,
                regia = Regia,
            },
            esecuzioni = risultati,
        };
        File.WriteAllText(final, JsonSerializer.Serialize(output, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"FINITO {inizioFinestra:O} - {fineFinestra:O}");
    }

    private static ServiceProvider CostruisciServizi(DefinizioneFascicolo definizione, string repoRoot, string apiKey, ContatoreChiamate contatore)
    {
        var services = new ServiceCollection();
        services.AddLogging(b => b.SetMinimumLevel(LogLevel.Warning));

        services.AddOpenRouterProvider(o =>
        {
            o.ApiKey = apiKey;
            o.Model = Modello;
            o.Seed = Seed;
            o.ProviderOrder = ["openai"];
            o.AllowFallbacks = false;
        }, providerKey: "openrouter-reale");

        services.AddSingleton(sp => new ContatoreAiClient(sp.GetRequiredKeyedService<IAiResponsesClient>("openrouter-reale"), contatore));
        services.AddKeyedSingleton<IAiResponsesClient>("llm", (sp, _) => sp.GetRequiredService<ContatoreAiClient>());

        services.AddSingleton<IDocumentParser>(_ => new CompositeDocumentParser(
        [
            new PlainTextDocumentParser(), new MarkdownDocumentParser(), new HtmlDocumentParser(),
            new PdfDocumentParser(), new WordDocumentParser(),
        ]));
        services.AddSingleton<IRiquadroLocator, PdfPigRiquadroLocator>();

        services.AddSingleton<IDefinizioneDocumentTypeClassifier>(sp => new DefinizioneDocumentTypeClassifier(
            definizione, sp.GetRequiredService<IDocumentParser>(), sp.GetRequiredKeyedService<IAiResponsesClient>("llm"), Modello));

        services.AddSingleton<IDefinizioneDocumentExtractor>(sp => new SchemaGuidedDefinizioneExtractor(
            definizione, sp.GetRequiredService<IDocumentParser>(), sp.GetRequiredKeyedService<IAiResponsesClient>("llm"), Modello,
            sp.GetRequiredService<IRiquadroLocator>()));

        services.AddSingleton<IAmlScreeningService>(_ => new PepListAmlScreeningService(new AmlScreeningOptions
        {
            PercorsoLista = Path.Combine(repoRoot, "data", "cqs-demo", "liste", "pep-test.json"),
        }));
        services.AddSingleton<IAmlScreeningGenerico>(sp => new AmlScreeningServiceGenericoAdapter(sp.GetRequiredService<IAmlScreeningService>()));

        services.AddOmniJudgeCore(o =>
        {
            o.ProviderKey = "llm";
            o.Model = Modello;
            o.Seed = Seed;
        });
        services.AddFileSystemRubrics(o => o.Path = Path.Combine(repoRoot, "rubrics"));

        return services.BuildServiceProvider();
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "rubrics")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Impossibile trovare la radice del repo.");
    }

    private static string ScratchDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "istruttoria-misure");
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>Conta ogni chiamata inviata al modello — condiviso fra tutte le porte (estrazione, classificazione, giudice) per una singola esecuzione (nuova istanza a ogni fascicolo, mai cumulativo fra esecuzioni).</summary>
    private sealed class ContatoreChiamate
    {
        private int _totale;
        public int Totale => _totale;
        public void Incrementa() => Interlocked.Increment(ref _totale);
    }

    /// <summary>Decoratore di <see cref="IAiResponsesClient"/> che conta ogni chiamata reale (tutti i metodi tranne <see cref="GetResponseAsync"/>, che rilegge una risposta già ottenuta senza consumarne una nuova) — usato per il criterio F2.5.3 con il modello vero, mirror del contatore fake già usato in <c>OrchestratoreIstruttoriaTests</c> (libreria).</summary>
    private sealed class ContatoreAiClient(IAiResponsesClient inner, ContatoreChiamate contatore) : IAiResponsesClient
    {
        public Task<string> OneShotAsync(string prompt, string? model = null, string? instructions = null, float? temperature = null, int? maxOutputTokens = null, IReadOnlyList<AiTool>? tools = null, CancellationToken ct = default)
        { contatore.Incrementa(); return inner.OneShotAsync(prompt, model, instructions, temperature, maxOutputTokens, tools, ct); }

        public Task<T> OneShotAsync<T>(string prompt, string? model = null, string? instructions = null, float? temperature = null, int? maxOutputTokens = null, IReadOnlyList<AiTool>? tools = null, CancellationToken ct = default)
        { contatore.Incrementa(); return inner.OneShotAsync<T>(prompt, model, instructions, temperature, maxOutputTokens, tools, ct); }

        public IAsyncEnumerable<string> OneShotStreamingAsync(string prompt, string? model = null, string? instructions = null, float? temperature = null, int? maxOutputTokens = null, CancellationToken ct = default)
        { contatore.Incrementa(); return inner.OneShotStreamingAsync(prompt, model, instructions, temperature, maxOutputTokens, ct); }

        public Task<AiResponse> CreateResponseAsync(AiRequestOptions options, CancellationToken ct = default)
        { contatore.Incrementa(); return inner.CreateResponseAsync(options, ct); }

        public IAsyncEnumerable<AiStreamingUpdate> CreateResponseStreamingAsync(AiRequestOptions options, CancellationToken ct = default)
        { contatore.Incrementa(); return inner.CreateResponseStreamingAsync(options, ct); }

        public Task<AiResponse> ContinueResponseAsync(string previousResponseId, string userMessage, AiRequestOptions? overrides = null, CancellationToken ct = default)
        { contatore.Incrementa(); return inner.ContinueResponseAsync(previousResponseId, userMessage, overrides, ct); }

        public IAsyncEnumerable<AiStreamingUpdate> ContinueResponseStreamingAsync(string previousResponseId, string userMessage, AiRequestOptions? overrides = null, CancellationToken ct = default)
        { contatore.Incrementa(); return inner.ContinueResponseStreamingAsync(previousResponseId, userMessage, overrides, ct); }

        public Task<string> SendChunkedAsync(IEnumerable<string> chunks, string? model = null, string? instructions = null, AiResponseFormat? responseFormat = null, CancellationToken ct = default)
        { contatore.Incrementa(); return inner.SendChunkedAsync(chunks, model, instructions, responseFormat, ct); }

        public Task<T> SendChunkedAsync<T>(IEnumerable<string> chunks, string? model = null, string? instructions = null, CancellationToken ct = default)
        { contatore.Incrementa(); return inner.SendChunkedAsync<T>(chunks, model, instructions, ct); }

        public Task<AiResponse> GetResponseAsync(string responseId, CancellationToken ct = default) =>
            inner.GetResponseAsync(responseId, ct); // rilettura, non una nuova chiamata al modello: non contata.

        public Task<AiResponse> SubmitFunctionCallOutputsAsync(string previousResponseId, IEnumerable<AiFunctionCallOutput> outputs, AiRequestOptions? overrides = null, CancellationToken ct = default)
        { contatore.Incrementa(); return inner.SubmitFunctionCallOutputsAsync(previousResponseId, outputs, overrides, ct); }

        public IAsyncEnumerable<AiStreamingUpdate> SubmitFunctionCallOutputsStreamingAsync(string previousResponseId, IEnumerable<AiFunctionCallOutput> outputs, AiRequestOptions? overrides = null, CancellationToken ct = default)
        { contatore.Incrementa(); return inner.SubmitFunctionCallOutputsStreamingAsync(previousResponseId, outputs, overrides, ct); }
    }
}
