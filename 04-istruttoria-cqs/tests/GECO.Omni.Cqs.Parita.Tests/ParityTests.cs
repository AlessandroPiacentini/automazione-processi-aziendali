using GECO.Omni.Istruttoria;
using GECO.Omni.Cqs;
using GECO.Omni.Cqs.Core;
using GECO.Omni.Cqs.Core.Validazione;
using GECO.Omni.Istruttoria.Core.Definizioni;
using GECO.Omni.Istruttoria.Core.Motori;
using Xunit;

namespace GECO.Omni.Cqs.Parita.Tests;

/// <summary>
/// Test di parità (spec §6) fra il motore cablato (<c>Cqs.*</c>) e il motore generico
/// (<c>Istruttoria.*</c> + <c>data/definizioni/cqs.yaml</c>) sui 25 fascicoli del corpus realistico,
/// con estrattore stub: i valori di campo vengono dalle ground truth del corpus
/// (<see cref="GroundTruth"/>), mai da una vera chiamata LLM — gira senza rete (spec §6 punto 4).
///
/// <b>Ambito di questa fase (Fase 3 — motori generici)</b>: confronta le decisioni deterministiche dei
/// motori — documenti riconosciuti, variante dedotta, completezza, riscontro cross-documento, calcolo
/// quota. Non copre AML/giudice di coerenza (già generici, spec §1.1, richiedono un LLM reale — fuori
/// scope per un test "senza rete") né l'esito finale orchestrato dall'agente (il modo in cui l'LLM
/// sceglie di valorizzare gli argomenti di <c>calcola_quota_cedibile</c> non è deterministico: quella
/// parità arriva in Fase 4+ con <c>[Trait("Category","Integration")]</c> e una chiave reale, sullo
/// stesso principio di <c>CorpusRealisticoAcceptanceTests</c>).
/// </summary>
public class ParityTests
{
    // Stessa esclusione di EstraiDocumentoTool.CampiEsclusiRiscontroCrossDocumento (Cqs.Tools):
    // RitenuteIrpef/Addizionali sono mensili su ObisM/CedolinoPensione/ComunicazioneCedibilitaInps e
    // annue su CertificazioneUnica (§3.3). Il lato cablato la applica esplicitamente; il lato generico
    // NON la applica (esclusi_da_confronto_automatico è vuoto in cqs.yaml) e si affida solo al filtro
    // per periodo — è esattamente questo che il test prova.
    private static readonly string[] CampiEsclusiCablato = ["RitenuteIrpef", "Addizionali"];

    private static readonly string[] CampiCrossDocumento =
        ["NettoMensile", "TfrMaturato", "CessioniODelegheInCorso", "RitenuteIrpef", "Addizionali"];

    private static readonly Lazy<DefinizioneFascicolo> Cqs = new(() =>
    {
        var esito = DefinizioniDiRepo.Carica("cqs");
        if (!esito.Validazione.Valida)
            throw new InvalidOperationException("cqs.yaml non valida: " + string.Join("; ", esito.Validazione.Errori.Select(e => e.Messaggio)));
        return esito.Definizione!;
    });

    public static IEnumerable<object[]> FascicoloIds()
    {
        var loader = new GalleriaCasiLoader(new GalleriaCasiOptions
        {
            PercorsoManifest = RepoRoot.Combina("data", "cqs-demo", "corpus", "realistico", "cqs-corpus", "manifest.json"),
        });
        return loader.CaricaManifestAsync().GetAwaiter().GetResult().Select(c => new object[] { c.Id });
    }

    private static async Task<(CasoGalleria Caso, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string?>> ValoriPerDocumento)> CaricaAsync(string fascicoloId)
    {
        var loader = new GalleriaCasiLoader(new GalleriaCasiOptions
        {
            PercorsoManifest = RepoRoot.Combina("data", "cqs-demo", "corpus", "realistico", "cqs-corpus", "manifest.json"),
        });
        var casi = await loader.CaricaManifestAsync();
        var caso = casi.First(c => c.Id == fascicoloId);
        var cartella = RepoRoot.Combina("data", "cqs-demo", "corpus", "realistico", "cqs-corpus", caso.Id);

        var valori = caso.Documenti.ToDictionary(
            d => d.Id,
            d => GroundTruth.Leggi(cartella, d.Tipo.ToString()));

        return (caso, valori);
    }

    [Theory]
    [MemberData(nameof(FascicoloIds))]
    public async Task Documenti_riconosciuti_dal_nome_file_combaciano(string fascicoloId)
    {
        var (caso, _) = await CaricaAsync(fascicoloId);

        var cablatoClassifier = new DocumentTypeClassifier(new NonInvocatoDocumentParser(), new NonInvocatoAiClient());
        var genericoClassifier = new DefinizioneDocumentTypeClassifier(Cqs.Value, new NonInvocatoDocumentParser(), new NonInvocatoAiClient());

        foreach (var doc in caso.Documenti)
        {
            var esitoCablato = await cablatoClassifier.ClassificaAsync(Stream.Null, doc.File);
            var esitoGenerico = await genericoClassifier.ClassificaAsync(Stream.Null, doc.File);

            Assert.Equal(doc.Tipo, esitoCablato.Tipo);
            Assert.Equal(TipoDocumentoMap.Generico(doc.Tipo), esitoGenerico.TipoDocumentoId);
        }
    }

    [Theory]
    [MemberData(nameof(FascicoloIds))]
    public async Task Variante_dedotta_combacia(string fascicoloId)
    {
        var (caso, _) = await CaricaAsync(fascicoloId);
        var tipiRiconosciuti = caso.Documenti.Select(d => d.Tipo).ToList();

        var plateaCablata = PlateaInferenza.Deduci(tipiRiconosciuti);
        var varianteGenerica = new DefinizioneVarianteInferenza(Cqs.Value).Deduci(tipiRiconosciuti.Select(TipoDocumentoMap.Generico));

        Assert.Equal(TipoDocumentoMap.Variante(plateaCablata), varianteGenerica);
        Assert.Equal(TipoDocumentoMap.Variante(caso.Platea), varianteGenerica);
    }

    [Theory]
    [MemberData(nameof(FascicoloIds))]
    public async Task Completezza_documentale_combacia(string fascicoloId)
    {
        var (caso, _) = await CaricaAsync(fascicoloId);

        var pratica = new Pratica(caso.Id, "tenant-parity", caso.Platea,
            caso.Documenti.Select(d => new DocumentoPratica(d.Id, d.Tipo, d.File, d.FormatoSorgente, [])).ToList());
        var esitoCablato = new CompletenessChecker().Verifica(pratica);

        var idGenerici = caso.Documenti.Select(d => TipoDocumentoMap.Generico(d.Tipo)).ToList();
        var variante = TipoDocumentoMap.Variante(caso.Platea);
        var esitoGenerico = new DefinizioneCompletenessChecker(Cqs.Value).Verifica(idGenerici, variante);

        Assert.Equal(esitoCablato.Completa, esitoGenerico.Completa);
        Assert.Equal(
            esitoCablato.Mancanti.Select(TipoDocumentoMap.Generico).OrderBy(x => x),
            esitoGenerico.Mancanti.OrderBy(x => x));
    }

    [Theory]
    [MemberData(nameof(FascicoloIds))]
    public async Task Riscontro_cross_documento_combacia_inclusi_i_fascicoli_pensionato(string fascicoloId)
    {
        var (caso, valori) = await CaricaAsync(fascicoloId);

        // ---- Cablato: CrossDocumentReconciler con l'esclusione hardcoded ----
        var documentiPratica = caso.Documenti
            .Select(d => new DocumentoPratica(
                d.Id, d.Tipo, d.File, d.FormatoSorgente,
                valori[d.Id].Select(kv => new CampoEstratto(kv.Key, kv.Value, 1.0, d.Id)).ToList()))
            .ToList();

        var campiViolatiCablato = new HashSet<string>();
        foreach (var campo in CampiCrossDocumento)
        {
            if (CampiEsclusiCablato.Contains(campo))
                continue;

            // Tappa 2, Decisione 1: il cablato confronta
            // "NettoMensile" alla cieca su tutti i documenti che lo riportano, incluso
            // certificato-stipendio-quota-cedibile — verificato su 17 fascicoli reali che quel campo NON
            // è la stessa grandezza di BustaPaga.NettoMensile (è AL LORDO delle cessioni già in corso,
            // NettoMensileCertificato nel motore generico) — un confronto a tolleranza fra i due era il
            // difetto che 12-nato-estero ha esposto. Il motore generico non lo confronta più (il campo
            // è stato rinominato, quindi esce dal riscontro per nome esatto); qui si esclude lo stesso
            // documento dal lato cablato SOLO per questo campo, per non confrontare due engine su una
            // grandezza che sappiamo non essere comparabile — non un indebolimento generico del test.
            var documentiPerConfronto = campo == "NettoMensile"
                ? documentiPratica.Where(d => d.Tipo != TipoDocumento.CertificatoStipendioQuotaCedibile).ToList()
                : documentiPratica;

            if (CrossDocumentReconciler.ConfrontaStrutturato(documentiPerConfronto, campo, 0.05m).Count > 0)
                campiViolatiCablato.Add(campo);
        }

        // ---- Generico: ConfrontoEngine, nessuna esclusione — solo il filtro per periodo (§3.3) ----
        var valoriPerCampo = new Dictionary<string, IReadOnlyList<ValoreDocumento>>();
        foreach (var campo in CampiCrossDocumento)
        {
            valoriPerCampo[campo] = caso.Documenti
                .Where(d => valori[d.Id].ContainsKey(campo))
                .Select(d => new ValoreDocumento(TipoDocumentoMap.Generico(d.Tipo), valori[d.Id][campo]))
                .ToList();
        }

        var schema = new DefinizioneSchemaProvider(Cqs.Value);
        var engine = new ConfrontoEngine(Cqs.Value, schema);
        var idGenerici = caso.Documenti.Select(d => TipoDocumentoMap.Generico(d.Tipo)).ToList();
        var esitiGenerici = engine.Valuta(valoriPerCampo, new Dictionary<string, GECO.Omni.Istruttoria.Valore>(), idGenerici);

        var campiViolatiGenerico = esitiGenerici
            .Where(e => e.Esito == "violato" && CampiCrossDocumento.Contains(NomeConfrontoACampo(e.ConfrontoId)))
            .Select(e => NomeConfrontoACampo(e.ConfrontoId))
            .ToHashSet();

        Assert.Equal(campiViolatiCablato.OrderBy(x => x), campiViolatiGenerico.OrderBy(x => x));
    }

    private static string NomeConfrontoACampo(string confrontoId) => confrontoId switch
    {
        "netto-coerente" => "NettoMensile",
        "tfr-coerente" => "TfrMaturato",
        "cessioni-in-corso-coerenti" => "CessioniODelegheInCorso",
        "ritenute-irpef-coerenti" => "RitenuteIrpef",
        "addizionali-coerenti" => "Addizionali",
        _ => confrontoId,
    };

    [Theory]
    [MemberData(nameof(FascicoloIds))]
    public async Task Calcolo_quota_cedibile_produce_lo_stesso_risultato_tramite_il_wrapper(string fascicoloId)
    {
        var (caso, valori) = await CaricaAsync(fascicoloId);

        var idGenerici = caso.Documenti.Select(d => TipoDocumentoMap.Generico(d.Tipo)).ToList();
        var variante = TipoDocumentoMap.Variante(caso.Platea);

        decimal? Consolida(string campo) => caso.Documenti
            .Select(d => valori[d.Id].GetValueOrDefault(campo))
            .Where(v => v is not null)
            .Select(v => decimal.Parse(v!, System.Globalization.CultureInfo.InvariantCulture))
            .Cast<decimal?>()
            .FirstOrDefault();

        var nettoMensile = Consolida("NettoMensile") ?? 0m;
        var tfrMaturato = Consolida("TfrMaturato") ?? 0m;
        var cessioniInCorso = Consolida("CessioniODelegheInCorso") ?? 0m;

        // F3.8 (difetto D8): questo test cerca solo un campo letteralmente chiamato "NettoMensile" —
        // per il privato è sempre e solo BustaPaga (mai NettoMensileCertificato, rinominato dalla
        // Decisione 1), quindi GIÀ AL NETTO delle cessioni in corso. QuotaCedibileCalcoloDominio.Esegui
        // ora corregge esattamente questo caso (privato, ramo "NettoMensile", cessioni>0): senza
        // applicare qui lo stesso aggiustamento, "risultatoDiretto" confronterebbe il wrapper corretto
        // con un riferimento che riproduce il vecchio bug — non più un confronto a parità di semantica.
        var nettoMensileDiretto = caso.Platea == Platea.DipendentePrivato && cessioniInCorso != 0m
            ? nettoMensile + cessioniInCorso
            : nettoMensile;

        var calcolatore = new QuotaCedibileCalculator();

        var risultatoDiretto = calcolatore.Calcola(new QuotaCedibileRequest(
            nettoMensileDiretto, DurataMesi: 120, TassoAnnuoNominale: 0.08m, tfrMaturato, cessioniInCorso, caso.Platea));

        var wrapper = new QuotaCedibileCalcoloDominio(calcolatore);
        var runner = new CalcoloRunner(Cqs.Value, new Dictionary<string, GECO.Omni.Istruttoria.ICalcoloDominio>
        {
            ["GECO.Omni.Cqs.Core.QuotaCedibileCalcoloDominio, GECO.Omni.Cqs.Core"] = wrapper,
        });

        var risultatoGenerico = runner.Esegui("quota-cedibile", new Dictionary<string, decimal?>
        {
            ["NettoMensile"] = nettoMensile,
            ["TfrMaturato"] = tfrMaturato,
            ["CessioniODelegheInCorso"] = cessioniInCorso,
        }, variante);

        Assert.Equal(risultatoDiretto.RataMassima, risultatoGenerico.Uscite["RataMassima"]);
        Assert.Equal(risultatoDiretto.ImportoErogabileStimato, risultatoGenerico.Uscite["ImportoErogabileStimato"]);
        Assert.Equal(risultatoDiretto.QuotaGiaImpegnata, risultatoGenerico.Uscite["QuotaGiaImpegnata"]);
        Assert.Equal(risultatoDiretto.QuotaResidua, risultatoGenerico.Uscite["QuotaResidua"]);
    }

    /// <summary>Mai invocato: nei 25 fascicoli il nome file combacia sempre con lo schema (§0 Fase 3), quindi la classificazione si ferma all'euristica del nome.</summary>
    private sealed class NonInvocatoDocumentParser : GECO.Omni.Memory.IDocumentParser
    {
        public bool CanParse(string mimeType) => throw new InvalidOperationException("Non atteso: la classificazione doveva fermarsi all'euristica del nome file.");
        public Task<GECO.Omni.Memory.ParsedDocument> ParseAsync(Stream content, string? sourceUri = null, CancellationToken ct = default) =>
            throw new InvalidOperationException("Non atteso: la classificazione doveva fermarsi all'euristica del nome file.");
    }

    /// <summary>Mai invocato, stesso principio di <see cref="NonInvocatoDocumentParser"/>.</summary>
    private sealed class NonInvocatoAiClient : GECO.Omni.Abstractions.IAiResponsesClient
    {
        private static InvalidOperationException Errore() => new("Non atteso: la classificazione doveva fermarsi all'euristica del nome file.");
        public Task<string> OneShotAsync(string prompt, string? model = null, string? instructions = null, float? temperature = null, int? maxOutputTokens = null, IReadOnlyList<GECO.Omni.Abstractions.AiTool>? tools = null, CancellationToken ct = default) => throw Errore();
        public Task<T> OneShotAsync<T>(string prompt, string? model = null, string? instructions = null, float? temperature = null, int? maxOutputTokens = null, IReadOnlyList<GECO.Omni.Abstractions.AiTool>? tools = null, CancellationToken ct = default) => throw Errore();
        public IAsyncEnumerable<string> OneShotStreamingAsync(string prompt, string? model = null, string? instructions = null, float? temperature = null, int? maxOutputTokens = null, CancellationToken ct = default) => throw Errore();
        public Task<GECO.Omni.Abstractions.AiResponse> CreateResponseAsync(GECO.Omni.Abstractions.AiRequestOptions options, CancellationToken ct = default) => throw Errore();
        public IAsyncEnumerable<GECO.Omni.Abstractions.AiStreamingUpdate> CreateResponseStreamingAsync(GECO.Omni.Abstractions.AiRequestOptions options, CancellationToken ct = default) => throw Errore();
        public Task<GECO.Omni.Abstractions.AiResponse> ContinueResponseAsync(string previousResponseId, string userMessage, GECO.Omni.Abstractions.AiRequestOptions? overrides = null, CancellationToken ct = default) => throw Errore();
        public IAsyncEnumerable<GECO.Omni.Abstractions.AiStreamingUpdate> ContinueResponseStreamingAsync(string previousResponseId, string userMessage, GECO.Omni.Abstractions.AiRequestOptions? overrides = null, CancellationToken ct = default) => throw Errore();
        public Task<string> SendChunkedAsync(IEnumerable<string> chunks, string? model = null, string? instructions = null, GECO.Omni.Abstractions.AiResponseFormat? responseFormat = null, CancellationToken ct = default) => throw Errore();
        public Task<T> SendChunkedAsync<T>(IEnumerable<string> chunks, string? model = null, string? instructions = null, CancellationToken ct = default) => throw Errore();
        public Task<GECO.Omni.Abstractions.AiResponse> GetResponseAsync(string responseId, CancellationToken ct = default) => throw Errore();
        public Task<GECO.Omni.Abstractions.AiResponse> SubmitFunctionCallOutputsAsync(string previousResponseId, IEnumerable<GECO.Omni.Abstractions.AiFunctionCallOutput> outputs, GECO.Omni.Abstractions.AiRequestOptions? overrides = null, CancellationToken ct = default) => throw Errore();
        public IAsyncEnumerable<GECO.Omni.Abstractions.AiStreamingUpdate> SubmitFunctionCallOutputsStreamingAsync(string previousResponseId, IEnumerable<GECO.Omni.Abstractions.AiFunctionCallOutput> outputs, GECO.Omni.Abstractions.AiRequestOptions? overrides = null, CancellationToken ct = default) => throw Errore();
    }
}
