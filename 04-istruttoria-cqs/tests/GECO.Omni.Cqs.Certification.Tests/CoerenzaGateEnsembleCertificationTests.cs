using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using GECO.Omni.Abstractions;
using GECO.Omni.Cqs;
using GECO.Omni.Cqs.Certification.Tests.Fakes;
using GECO.Omni.Cqs.Core;
using GECO.Omni.Judge;
using GECO.Omni.Judge.Core;
using GECO.Omni.Judge.Rubrics;
using GECO.Omni.Providers.OpenAi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace GECO.Omni.Cqs.Certification.Tests;

/// <summary>
/// <c>docs/plans/cqs-task-giudice-robusto.md</c> (finding 05): il gate di coerenza
/// (<see cref="CoerenzaDocumentaleGate"/>) è affidabile ma non deterministico — 4 run reali
/// identiche sul fascicolo 05 avevano dato 3 Gate e 1 Pass (~75%, misurato in
/// <c>CorpusRealisticoAcceptanceTests</c>, non qui). Questo harness misura, su ripetizioni reali
/// (non un solo run), se l'ensemble (N=3 chiamate parallele allo stesso giudice, combinate
/// <c>AnyOf</c>/<c>MajorityOf</c> — vedi <see cref="CoerenzaEnsembleOptions"/>) più la rubrica
/// irrigidita risolvono il problema: recall sui fascicoli incoerenti (05 pensionato reddito-CU +
/// 22/23/24 privato datore/qualifica/anzianità-TFR, criteri diversi dal solo reddito) e falsi
/// positivi sui 9 fascicoli puliti del corpus (3 per platea), ciascuno ripetuto
/// <see cref="Ripetizioni"/> volte.
///
/// <b>Riuso dell'estrazione</b>: stesso principio di
/// <c>CoerenzaGateCertificationTests.Misura_gate_sui_fascicoli_incoerenza_cu_del_corpus_realistico</c> —
/// i campi estratti vengono letti dal report R6/R6-bis già committato
/// (<c>data/cqs-demo/corpus/realistico/cqs-corpus/reports/estrazione-realistico.json</c>, resa
/// <c>pulito</c>, modello <c>gpt-4.1-mini</c>), zero nuove chiamate di estrazione: solo il gate di
/// coerenza (<c>gpt-4.1</c> pieno, per vincolo del task) genera traffico reale qui.
///
/// <c>[Trait("Category", "Certification")]</c>, no-op senza <c>OPENAI_API_KEY</c>. Nessun gate hard
/// sulle soglie di recall/FP: si misura e si riporta (stesso principio di
/// <c>CoerenzaGateCertificationTests</c>) — l'unico assert è l'assenza di eccezioni infrastrutturali.
/// </summary>
[Trait("Category", "Certification")]
public class CoerenzaGateEnsembleCertificationTests
{
    private const string OpenAiProviderKey = "openai";
    private const string GiudiceModello = "gpt-4.1";
    private const string TenantId = "cert-giudice-robusto";
    private const string ModelloEstrazioneRiusato = "gpt-4.1-mini";
    private const int Ripetizioni = 10;

    private static readonly (string FascicoloId, string TipoIncoerenza)[] FascicoliIncoerenti =
    [
        ("05-pensionato-incoerenza-cu-busta-gremese", "coerenza-reddito (pensionato, OBIS/M vs CU)"),
        ("22-privato-incoerenza-datore-mazzanti", "datore-incoerente"),
        ("23-privato-incoerenza-qualifica-rubbia", "qualifica-importo-incoerente"),
        ("24-privato-incoerenza-anzianita-tfr-franzese", "anzianita-tfr-incoerente"),
    ];

    private static readonly string[] FascicoliPuliti =
    [
        "01-pensionato-pulito-mezzetta", "02-pensionato-pulito-versace", "03-pensionato-pulito-bottigliero",
        "08-statale-pulito-pacillo", "09-statale-pulito-vismara", "10-statale-pulito-pezzali",
        "15-privato-pulito-soderini", "16-privato-pulito-almagià", "17-privato-pulito-stein",
    ];

    private static string RepoRoot => TrovaRepoRoot();
    private static string CorpusRealisticoRoot => Path.Combine(RepoRoot, "data", "cqs-demo", "corpus", "realistico", "cqs-corpus");
    private static string ReportsDir => Path.Combine(CorpusRealisticoRoot, "reports");

    private sealed record CampoEstrazioneReale(
        [property: JsonPropertyName("Nome")] string Nome,
        [property: JsonPropertyName("Effettivo")] string? Effettivo,
        [property: JsonPropertyName("Confidence")] double Confidence);

    private sealed record DocumentoEstrazioneReale(
        [property: JsonPropertyName("FascicoloId")] string FascicoloId,
        [property: JsonPropertyName("Tipo")] string Tipo,
        [property: JsonPropertyName("Resa")] string Resa,
        [property: JsonPropertyName("Modello")] string Modello,
        [property: JsonPropertyName("Rifiutato")] bool Rifiutato,
        [property: JsonPropertyName("campi")] IReadOnlyList<CampoEstrazioneReale> Campi);

    private sealed record ReportEstrazioneReale([property: JsonPropertyName("perDocumento")] IReadOnlyList<DocumentoEstrazioneReale> PerDocumento);

    private sealed record RigaRipetizione(
        string FascicoloId, bool EtichettaIncoerente, string? Tipo, int Ripetizione,
        bool VerdettoIncoerente, IReadOnlyList<string> Incongruenze, IReadOnlyList<string> Motivazioni,
        decimal CostoUsd, int InputTokens, int OutputTokens, long LatenzaMs, string? Errore);

    /// <summary>
    /// Limitatore a finestra scorrevole (60s) sui token richiesti al giudice: <c>docs/plans/cqs-task-giudice-robusto.md</c>
    /// misura un tetto reale di 30.000 TPM per <c>gpt-4.1</c> su questo account, e un singolo giudizio
    /// ensemble (3 chiamate concorrenti × ~9.500-9.700 token) richiede da solo ~28.500-29.100 token —
    /// quasi l'intero budget in un colpo. Senza spaziare le ripetizioni, la misura satura il TPM alla
    /// seconda ripetizione e ogni chiamata successiva degrada a <c>Inconclusive</c> (misurato: fino
    /// all'82% delle chiamate ensemble), contaminando recall/FP con rumore di rate limit invece che
    /// con un giudizio reale. Riserva <paramref name="tokenStimati"/> PRIMA della chiamata (non dopo,
    /// quando la risposta è già arrivata) — la prenotazione è ciò che ordina le ripetizioni nel tempo.
    /// </summary>
    private sealed class LimitatoreTokenAlMinuto(int budgetPerMinuto)
    {
        private readonly Queue<(TimeSpan Istante, int Token)> _finestra = new();
        private readonly Stopwatch _orologio = Stopwatch.StartNew();
        private readonly Lock _lock = new();

        public async Task AttendiEPrenotaAsync(int tokenStimati, CancellationToken ct)
        {
            while (true)
            {
                TimeSpan attesa;
                lock (_lock)
                {
                    var adesso = _orologio.Elapsed;
                    while (_finestra.Count > 0 && adesso - _finestra.Peek().Istante > TimeSpan.FromMinutes(1))
                        _finestra.Dequeue();

                    var usatiFinestra = _finestra.Sum(f => f.Token);
                    if (usatiFinestra + tokenStimati <= budgetPerMinuto)
                    {
                        _finestra.Enqueue((adesso, tokenStimati));
                        return;
                    }

                    var piuVecchio = _finestra.Peek();
                    attesa = TimeSpan.FromMinutes(1) - (adesso - piuVecchio.Istante) + TimeSpan.FromSeconds(1);
                }
                await Task.Delay(attesa > TimeSpan.Zero ? attesa : TimeSpan.FromSeconds(1), ct);
            }
        }
    }

    /// <summary><see cref="ILoggerProvider"/> che appende su file (flush immediato per riga) — visibile in tempo reale con un tail, stesso principio del progress.log.</summary>
    private sealed class FileLoggerProvider(string percorso) : ILoggerProvider
    {
        private readonly Lock _lock = new();

        public ILogger CreateLogger(string categoryName) => new FileLogger(categoryName, percorso, _lock);
        public void Dispose() { }

        private sealed class FileLogger(string categoria, string percorso, Lock scrittura) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                if (!IsEnabled(logLevel)) return;
                lock (scrittura)
                    File.AppendAllText(percorso, $"[{DateTimeOffset.UtcNow:HH:mm:ss}] [{logLevel}] {categoria}: {formatter(state, exception)}\n");
            }
        }
    }

    /// <summary>Costruisce una <see cref="Pratica"/> dal report di estrazione reale già committato — nessuna nuova chiamata di estrazione.</summary>
    private static Pratica CostruisciPratica(string fascicoloId, ReportEstrazioneReale report)
    {
        var documentiReali = report.PerDocumento
            .Where(d => d.FascicoloId == fascicoloId && d.Resa == "pulito" && d.Modello == ModelloEstrazioneRiusato && !d.Rifiutato)
            .ToList();
        if (documentiReali.Count == 0)
            throw new InvalidOperationException($"Nessun documento (resa pulito, {ModelloEstrazioneRiusato}, non rifiutato) trovato per '{fascicoloId}' nel report di estrazione — dato mancante, non un problema del gate.");

        var documenti = documentiReali.Select(d => new DocumentoPratica(
            d.Tipo, Enum.Parse<TipoDocumento>(d.Tipo), $"{d.Tipo}.pdf", "pdf",
            d.Campi.Select(c => new CampoEstratto(c.Nome, c.Effettivo, c.Confidence, d.Tipo)).ToList())).ToList();

        var platea = fascicoloId switch
        {
            _ when fascicoloId.Contains("pensionato") => Platea.PensionatoInps,
            _ when fascicoloId.Contains("statale") => Platea.DipendentePubblicoNoiPA,
            _ when fascicoloId.Contains("privato") => Platea.DipendentePrivato,
            _ => throw new InvalidOperationException($"Platea non deducibile dall'id fascicolo '{fascicoloId}'."),
        };

        return new Pratica(fascicoloId, TenantId, platea, documenti);
    }

    /// <summary>
    /// DI minima per il gate ensemble a chiave reale — stesso wiring di
    /// <c>CoerenzaGateCertificationTests.CostruisciGate</c>, con l'aggiunta di un logger su file (a
    /// differenza dell'altro harness): qui i warning di <c>LlmJudge</c> (429/backoff, verdetti
    /// strutturalmente invalidi) sono il segnale che distingue una misura pulita da una contaminata
    /// dal rate limit — non vanno silenziati.
    /// </summary>
    private static (ServiceProvider Provider, CoerenzaDocumentaleGate Gate, InMemoryUsageSink UsageSink) CostruisciGate(string apiKey, CoerenzaEnsembleOptions ensembleOptions, string logPath)
    {
        var loggerFactory = LoggerFactory.Create(b => b.AddProvider(new FileLoggerProvider(logPath)));
        var services = new ServiceCollection();
        services.AddSingleton<ILoggerFactory>(loggerFactory);
        services.AddLogging();
        var usageSink = new InMemoryUsageSink();
        services.AddSingleton<IAiUsageSink>(usageSink);
        services.AddOpenAiProvider(opts => opts.ApiKey = apiKey, providerKey: OpenAiProviderKey);
        services.AddOmniJudgeCore(o =>
        {
            o.ProviderKey = OpenAiProviderKey;
            o.Model = GiudiceModello;
        });
        services.AddFileSystemRubrics(o => o.Path = Path.Combine(RepoRoot, "rubrics"));

        var provider = services.BuildServiceProvider();
        var judgeService = provider.GetRequiredService<IJudgeService>();
        return (provider, new CoerenzaDocumentaleGate(judgeService, ensembleOptions), usageSink);
    }

    [Fact]
    public async Task Misura_recall_e_falsi_positivi_dell_ensemble_su_ripetizioni_reali()
    {
        var apiKey = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
        if (string.IsNullOrWhiteSpace(apiKey))
            return; // Nessuna credenziale live disponibile: no-op, come i test Integration.

        Directory.CreateDirectory(ReportsDir);
        var reportEstrazionePath = Path.Combine(ReportsDir, "estrazione-realistico.json");
        var reportEstrazione = JsonSerializer.Deserialize<ReportEstrazioneReale>(
            File.ReadAllText(reportEstrazionePath), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidOperationException($"{reportEstrazionePath} vuoto o non deserializzabile.");

        var pratiche = new Dictionary<string, Pratica>();
        foreach (var (fascicoloId, _) in FascicoliIncoerenti)
            pratiche[fascicoloId] = CostruisciPratica(fascicoloId, reportEstrazione);
        foreach (var fascicoloId in FascicoliPuliti)
            pratiche[fascicoloId] = CostruisciPratica(fascicoloId, reportEstrazione);

        // Log di avanzamento (una riga per ripetizione, flush immediato) — stesso principio di
        // RealisticoExtractionCertificationTests: con lo spaziamento a finestra TPM sotto, la corsa
        // dura ~2 ore (13 fascicoli × 10 ripetizioni, ~1 ripetizione al minuto) senza altro segnale
        // osservabile finché non finisce.
        var progressoPath = Path.Combine(ReportsDir, "progress-ensemble-coerenza.log");
        File.WriteAllText(progressoPath, "");
        var totale = (FascicoliIncoerenti.Length + FascicoliPuliti.Length) * Ripetizioni;
        var indiceProgresso = 0;
        void LogProgresso(string voce)
        {
            indiceProgresso++;
            File.AppendAllText(progressoPath, $"{indiceProgresso}/{totale}\t{voce}\n");
        }

        var logPath = Path.Combine(ReportsDir, "gate-warnings.log");
        File.WriteAllText(logPath, "");
        var (provider, gate, usageSink) = CostruisciGate(apiKey, new CoerenzaEnsembleOptions { Size = 3, Mode = CoerenzaEnsembleMode.AnyOf }, logPath);
        await using var _ = provider;

        // Budget conservativo sotto il tetto reale misurato (30.000 TPM per gpt-4.1 su questo
        // account): un giudizio ensemble da solo chiede ~28.500-29.100 token (3 × ~9.500-9.700),
        // quindi il limitatore di fatto spazia le ripetizioni a ~1/minuto — non è possibile scendere
        // sotto senza ridurre l'ensemble o il prompt (vedi il commento sui token medi nel report finale).
        var limitatore = new LimitatoreTokenAlMinuto(budgetPerMinuto: 29_500);
        const int stimaTokenPerRipetizione = 29_000;

        var righe = new List<RigaRipetizione>();

        async Task MisuraFascicoloAsync(string fascicoloId, bool etichettaIncoerente, string? tipo)
        {
            var pratica = pratiche[fascicoloId];
            for (var rep = 1; rep <= Ripetizioni; rep++)
            {
                await limitatore.AttendiEPrenotaAsync(stimaTokenPerRipetizione, default);

                var indicePrima = usageSink.Conteggio;
                var cronometro = Stopwatch.StartNew();
                string? errore = null;
                var verdettoIncoerente = false;
                IReadOnlyList<string> incongruenze = [];
                IReadOnlyList<string> motivazioni = [];
                try
                {
                    var esito = await gate.ValutaAsync(pratica);
                    verdettoIncoerente = !esito.Coerente;
                    incongruenze = esito.Incongruenze;
                    motivazioni = esito.Motivazioni;
                }
                catch (Exception ex)
                {
                    errore = $"Eccezione durante la valutazione del gate: {ex.GetType().Name}: {ex.Message}";
                }
                cronometro.Stop();

                var usi = usageSink.Da(indicePrima);
                var inputTok = usi.Sum(u => u.InputTokens);
                var outputTok = usi.Sum(u => u.OutputTokens);
                var costo = GECO.Omni.Pricing.Providers.OpenAi.OpenAiPricing.Get(GiudiceModello)?
                    .CalculateUsd(inputTok, outputTok) ?? 0m;

                righe.Add(new RigaRipetizione(fascicoloId, etichettaIncoerente, tipo, rep, verdettoIncoerente, incongruenze, motivazioni, costo, inputTok, outputTok, cronometro.ElapsedMilliseconds, errore));
                LogProgresso($"{fascicoloId}\trep {rep}/{Ripetizioni}\tincoerente={verdettoIncoerente}\ttoken={inputTok + outputTok}\terrore={errore ?? "no"}");
            }
        }

        foreach (var (fascicoloId, tipo) in FascicoliIncoerenti)
            await MisuraFascicoloAsync(fascicoloId, etichettaIncoerente: true, tipo);
        foreach (var fascicoloId in FascicoliPuliti)
            await MisuraFascicoloAsync(fascicoloId, etichettaIncoerente: false, tipo: null);

        var avvisiRateLimit = File.Exists(logPath)
            ? File.ReadAllLines(logPath).Count(riga => riga.Contains("rate limit", StringComparison.OrdinalIgnoreCase) || riga.Contains("429"))
            : 0;
        ScriviReport(righe, CoerenzaEnsembleMode.AnyOf, avvisiRateLimit);

        var erroriInfrastrutturali = righe.Where(r => r.Errore is not null).ToList();
        Assert.True(
            erroriInfrastrutturali.Count == 0,
            "Il gate deve produrre un verdetto per ogni ripetizione senza eccezioni infrastrutturali " +
            $"(non un gate su recall/FP, quelli si misurano soltanto): {string.Join(", ", erroriInfrastrutturali.Select(r => $"{r.FascicoloId}#{r.Ripetizione}: {r.Errore}"))}");
    }

    private static void ScriviReport(List<RigaRipetizione> righe, CoerenzaEnsembleMode modalita, int avvisiRateLimit)
    {
        var incoerenti = righe.Where(r => r.EtichettaIncoerente).ToList();
        var puliti = righe.Where(r => !r.EtichettaIncoerente).ToList();

        var recallPerFascicolo = incoerenti
            .GroupBy(r => new { r.FascicoloId, r.Tipo })
            .Select(g => new
            {
                g.Key.FascicoloId,
                g.Key.Tipo,
                ripetizioni = g.Count(),
                gate = g.Count(r => r.VerdettoIncoerente),
                recall = (double)g.Count(r => r.VerdettoIncoerente) / g.Count(),
            })
            .OrderBy(x => x.FascicoloId)
            .ToList();

        var fpPerFascicolo = puliti
            .GroupBy(r => r.FascicoloId)
            .Select(g => new
            {
                FascicoloId = g.Key,
                ripetizioni = g.Count(),
                bloccatiPerErrore = g.Count(r => r.VerdettoIncoerente),
                tassoFp = (double)g.Count(r => r.VerdettoIncoerente) / g.Count(),
            })
            .OrderBy(x => x.FascicoloId)
            .ToList();

        var recallComplessivo = incoerenti.Count == 0 ? 0d : (double)incoerenti.Count(r => r.VerdettoIncoerente) / incoerenti.Count;
        var fpComplessivo = puliti.Count == 0 ? 0d : (double)puliti.Count(r => r.VerdettoIncoerente) / puliti.Count;

        var jsonReport = new
        {
            modalitaEnsemble = modalita.ToString(),
            dimensioneEnsemble = 3,
            ripetizioniPerFascicolo = Ripetizioni,
            recallComplessivo,
            targetRecall = ">=95%",
            fpComplessivo,
            targetFp = "<=5%",
            costoTotaleUsd = righe.Sum(r => r.CostoUsd),
            costoMedioPerGiudizioEnsembleUsd = righe.Count > 0 ? righe.Sum(r => r.CostoUsd) / righe.Count : 0,
            tokenMediInputPerGiudizioEnsemble = righe.Count > 0 ? righe.Average(r => r.InputTokens) : 0,
            tokenMediOutputPerGiudizioEnsemble = righe.Count > 0 ? righe.Average(r => r.OutputTokens) : 0,
            tokenMediPerChiamataSingola = righe.Count > 0 ? righe.Average(r => (double)(r.InputTokens + r.OutputTokens) / 3) : 0,
            latenzaMediaMs = righe.Count > 0 ? righe.Average(r => r.LatenzaMs) : 0,
            latenzaMaxMs = righe.Count > 0 ? righe.Max(r => r.LatenzaMs) : 0,
            avvisiRateLimitDurantelaMisura = avvisiRateLimit,
            recallPerFascicolo,
            fpPerFascicolo,
            dettaglio = righe.Select(r => new
            {
                r.FascicoloId, r.EtichettaIncoerente, r.Tipo, r.Ripetizione, r.VerdettoIncoerente,
                r.Incongruenze, r.Motivazioni, r.CostoUsd, r.InputTokens, r.OutputTokens, r.LatenzaMs, r.Errore,
            }),
        };

        File.WriteAllText(
            Path.Combine(ReportsDir, "ensemble-coerenza-ripetizioni.json"),
            JsonSerializer.Serialize(jsonReport, new JsonSerializerOptions { WriteIndented = true }));

        var md = new StringBuilder();
        md.AppendLine("# Report — robustezza del gate di coerenza (ensemble su ripetizioni reali)");
        md.AppendLine();
        md.AppendLine($"`docs/plans/cqs-task-giudice-robusto.md`. Ensemble N=3, modalità **{modalita}**, giudice `{GiudiceModello}`, {Ripetizioni} ripetizioni per fascicolo, " +
                       $"{FascicoliIncoerenti.Length} fascicoli incoerenti + {FascicoliPuliti.Length} fascicoli puliti del corpus realistico.");
        md.AppendLine();
        md.AppendLine($"- **Recall complessivo (incoerenti gated)**: **{recallComplessivo:P1}** — target ≥95%.");
        md.AppendLine($"- **Falsi positivi complessivi (puliti bloccati)**: **{fpComplessivo:P1}** — target ≤5%.");
        md.AppendLine($"- Costo totale: ${righe.Sum(r => r.CostoUsd):0.0000} — costo medio per giudizio ensemble (3 chiamate): ${(righe.Count > 0 ? righe.Sum(r => r.CostoUsd) / righe.Count : 0):0.0000}");
        md.AppendLine($"- Token medi per giudizio ensemble: {(righe.Count > 0 ? righe.Average(r => r.InputTokens) : 0):0} input + {(righe.Count > 0 ? righe.Average(r => r.OutputTokens) : 0):0} output — " +
                       $"~{(righe.Count > 0 ? righe.Average(r => (double)(r.InputTokens + r.OutputTokens) / 3) : 0):0} token per singola chiamata al giudice (3 per giudizio).");
        md.AppendLine($"- Latenza media per giudizio ensemble: {(righe.Count > 0 ? righe.Average(r => r.LatenzaMs) : 0):0} ms (max {(righe.Count > 0 ? righe.Max(r => r.LatenzaMs) : 0)} ms) — esclude l'attesa del limitatore TPM tra una ripetizione e l'altra.");
        md.AppendLine($"- Avvisi di rate limit (HTTP 429) osservati durante la misura: **{avvisiRateLimit}** — con lo spaziamento a finestra TPM applicato qui, atteso vicino a zero.");
        md.AppendLine();

        md.AppendLine("## Recall per fascicolo incoerente");
        md.AppendLine();
        md.AppendLine("| Fascicolo | Criterio | Gate/Ripetizioni | Recall |");
        md.AppendLine("|---|---|---|---|");
        foreach (var r in recallPerFascicolo)
            md.AppendLine($"| {r.FascicoloId} | {r.Tipo} | {r.gate}/{r.ripetizioni} | {r.recall:P1} |");
        md.AppendLine();

        md.AppendLine("## Falsi positivi per fascicolo pulito");
        md.AppendLine();
        md.AppendLine("| Fascicolo | Bloccati/Ripetizioni | Tasso FP |");
        md.AppendLine("|---|---|---|");
        foreach (var r in fpPerFascicolo)
            md.AppendLine($"| {r.FascicoloId} | {r.bloccatiPerErrore}/{r.ripetizioni} | {r.tassoFp:P1} |");
        md.AppendLine();

        File.WriteAllText(Path.Combine(ReportsDir, "ensemble-coerenza-ripetizioni.md"), md.ToString());
    }

    private static string TrovaRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "GECO.Omni.Cqs.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? Directory.GetCurrentDirectory();
    }
}
