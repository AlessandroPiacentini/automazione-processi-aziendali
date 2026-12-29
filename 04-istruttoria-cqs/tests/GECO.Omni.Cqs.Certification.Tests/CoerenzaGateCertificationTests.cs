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
/// R5 di <c>docs/plans/cqs-readiness-e-certificazione.md</c> — §5.2 "Precision/recall dei gate":
/// misura recall (sugli incoerenti) e tasso di falsi positivi (sui coerenti) di
/// <see cref="CoerenzaDocumentaleGate"/> (AI-as-a-judge, rubrica <c>cqs-coerenza-documentale</c>,
/// modello <c>gpt-4.1</c>) su un corpus etichettato di 20 fascicoli sintetici
/// (<c>data/cqs-demo/corpus/coerenza/manifest.json</c>).
///
/// <b>Scelta deliberata: niente estrazione, solo il gate.</b> A differenza del corpus realistico
/// (<c>data/cqs-demo/corpus/realistico/cqs-corpus/</c>, documenti reali che richiedono
/// <see cref="IDocumentExtractor"/>), qui i <see cref="CampoEstratto"/> sono forniti direttamente
/// come dati strutturati nel manifest — i <see cref="Pratica"/> vengono costruiti a mano, non
/// passando per l'estrazione reale. Questo isola la misura da un secondo confondente
/// (l'accuratezza dell'estrazione, già misurata separatamente in D1/D3/D4): un errore di lettura
/// LLM potrebbe far scattare o mancare il gate per ragioni indipendenti dalla qualità della
/// rubrica/del giudice, che è esattamente ciò che questo harness deve isolare.
///
/// <b>No-op senza <c>OPENAI_API_KEY</c></b>, stesso pattern degli altri harness
/// <c>Category=Certification</c>. <b>Nessun gate hard sulle soglie di recall/falsi positivi</b>: si
/// misura e si riporta, la calibrazione (rubrica o soglie) è una decisione successiva esplicita —
/// l'unico assert è che il gate produca un verdetto per tutti i 20 fascicoli senza eccezioni
/// impreviste (un errore infrastrutturale, non un giudizio sbagliato del judge).
///
/// <b>R5-bis</b>: dopo aver ampliato la
/// rubrica (criteri dedicati per datore/qualifica-importo/anzianità-TFR + reddito bidirezionale),
/// aggiunge una seconda misura mirata sui 3 fascicoli reali <c>incoerenza-cu-busta</c> del corpus
/// realistico (R6) — <see cref="Misura_gate_sui_fascicoli_incoerenza_cu_del_corpus_realistico"/> —
/// che riusa i campi già estratti (zero nuove chiamate di estrazione) e chiama il gate reale per
/// verificare che il caso "CU sovrastimata del ~35%" (prima ignorato dal criterio unidirezionale)
/// sia ora correttamente bloccato.
/// </summary>
[Trait("Category", "Certification")]
public class CoerenzaGateCertificationTests
{
    private const string OpenAiProviderKey = "openai";
    private const string GiudiceModello = "gpt-4.1";
    private const string TenantId = "cert-r5-coerenza";

    private static readonly string CorpusRoot = Path.Combine(TrovaRepoRoot(), "data", "cqs-demo", "corpus", "coerenza");
    private static readonly string ReportsDir = Path.Combine(CorpusRoot, "reports");
    private static readonly string CorpusRealisticoRoot = Path.Combine(TrovaRepoRoot(), "data", "cqs-demo", "corpus", "realistico", "cqs-corpus");

    private sealed record ManifestDocumento(string Id, string Tipo, string NomeFile, JsonElement Campi);
    private sealed record ManifestFascicolo(
        string Id, string Etichetta, string? TipoIncoerenza, string? TipoVariazione,
        string Descrizione, IReadOnlyList<ManifestDocumento> Documenti);
    private sealed record Manifest(string Descrizione, string RubricId, IReadOnlyList<ManifestFascicolo> Fascicoli);

    private sealed record RigaReport(
        string FascicoloId, bool EtichettaIncoerente, string? Tipo, bool VerdettoIncoerente, bool Corretto,
        IReadOnlyList<string> Incongruenze, IReadOnlyList<string> Motivazioni,
        int InputTokens, int OutputTokens, decimal CostoUsd, long LatenzaMs, string? Errore);

    /// <summary>
    /// Sanity check deterministico (nessuna chiave, nessuna chiamata LLM): il manifest si carica, ha
    /// la composizione attesa (10 incoerenti + 10 coerenti, tipi variati) e ogni fascicolo costruisce
    /// una <see cref="Pratica"/> valida con tutti i campi attesi — separa gli errori di dati/parsing
    /// dagli errori di giudizio del gate, che richiedono invece <c>OPENAI_API_KEY</c>.
    /// </summary>
    [Fact]
    public void Corpus_manifest_si_carica_e_costruisce_pratiche_valide()
    {
        var manifest = LeggiManifest();

        Assert.Equal(20, manifest.Fascicoli.Count);
        var incoerenti = manifest.Fascicoli.Where(f => f.Etichetta == "incoerente").ToList();
        var coerenti = manifest.Fascicoli.Where(f => f.Etichetta == "coerente").ToList();
        Assert.Equal(10, incoerenti.Count);
        Assert.Equal(10, coerenti.Count);
        Assert.True(incoerenti.Select(f => f.TipoIncoerenza).Distinct().Count() >= 4, "I tipi di incoerenza devono essere variati.");
        Assert.All(incoerenti, f => Assert.NotNull(f.TipoIncoerenza));
        Assert.All(coerenti, f => Assert.NotNull(f.TipoVariazione));

        foreach (var fascicolo in manifest.Fascicoli)
        {
            var pratica = CostruisciPratica(fascicolo);
            Assert.Equal(4, pratica.Documenti.Count);
            Assert.All(pratica.Documenti, d => Assert.NotEmpty(d.Campi));
            Assert.All(pratica.Documenti, d => Assert.All(d.Campi, c => Assert.Equal(d.Id, c.DocumentoFonteId)));
        }

        // Duplicazione voluta (come CampiCriticiSenzaChecksum in Cqs.Tools/EstraiDocumentoTool.cs):
        // ogni fascicolo con CessioniODelegheInCorso o QuotaGiaImpegnata diverse da zero deve essere
        // coerente tra busta paga e certificato (altrimenti il corpus stesso introdurrebbe rumore
        // cross-documento non intenzionale, confondendo la misura del gate con quella del reconciler).
        foreach (var fascicolo in manifest.Fascicoli)
        {
            var pratica = CostruisciPratica(fascicolo);
            var cessioniBusta = pratica.Documenti.First(d => d.Tipo == TipoDocumento.BustaPaga).Campi.First(c => c.Nome == "CessioniODelegheInCorso").Valore;
            var cessioniCertificato = pratica.Documenti.First(d => d.Tipo == TipoDocumento.CertificatoStipendioQuotaCedibile).Campi.First(c => c.Nome == "CessioniODelegheInCorso").Valore;
            Assert.Equal(cessioniBusta, cessioniCertificato);
        }
    }

    /// <summary>DI minima condivisa dai due test a chiave reale di questa classe — un solo posto dove il wiring del giudice può disallinearsi.</summary>
    private static (ServiceProvider Provider, CoerenzaDocumentaleGate Gate, InMemoryUsageSink UsageSink) CostruisciGate(string apiKey)
    {
        var loggerFactory = LoggerFactory.Create(b => { });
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
        services.AddFileSystemRubrics(o => o.Path = Path.Combine(TrovaRepoRoot(), "rubrics"));

        var provider = services.BuildServiceProvider();
        var judgeService = provider.GetRequiredService<IJudgeService>();
        return (provider, new CoerenzaDocumentaleGate(judgeService), usageSink);
    }

    [Fact]
    public async Task Misura_recall_e_falsi_positivi_del_gate_coerenza_su_corpus_etichettato()
    {
        var apiKey = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
        if (string.IsNullOrWhiteSpace(apiKey))
            return; // Nessuna credenziale live disponibile: no-op, come i test Integration.

        Directory.CreateDirectory(ReportsDir);
        var manifest = LeggiManifest();

        var (provider, gate, usageSink) = CostruisciGate(apiKey);
        await using var _ = provider;

        var righe = new List<RigaReport>();

        foreach (var fascicolo in manifest.Fascicoli)
        {
            var pratica = CostruisciPratica(fascicolo);
            var etichettaIncoerente = fascicolo.Etichetta == "incoerente";
            var tipo = fascicolo.TipoIncoerenza ?? fascicolo.TipoVariazione;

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
            var costo = GECO.Omni.Pricing.Providers.OpenAi.OpenAiPricing.Get(GiudiceModello)?.CalculateUsd(inputTok, outputTok) ?? 0m;

            var corretto = errore is null && verdettoIncoerente == etichettaIncoerente;

            righe.Add(new RigaReport(
                fascicolo.Id, etichettaIncoerente, tipo, verdettoIncoerente, corretto,
                incongruenze, motivazioni, inputTok, outputTok, costo, cronometro.ElapsedMilliseconds, errore));
        }

        ScriviReport(righe);

        var erroriInfrastrutturali = righe.Where(r => r.Errore is not null).ToList();
        Assert.True(
            erroriInfrastrutturali.Count == 0,
            "Il gate deve produrre un verdetto per tutti i fascicoli senza eccezioni infrastrutturali " +
            $"(non un gate su recall/falsi positivi, quelli si misurano soltanto): {string.Join(", ", erroriInfrastrutturali.Select(r => $"{r.FascicoloId}: {r.Errore}"))}");
    }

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

    private sealed record RisultatoIncoerenzaCu(
        string FascicoloId, bool Coerente, IReadOnlyList<string> Incongruenze, IReadOnlyList<string> Motivazioni,
        decimal CostoUsd, long LatenzaMs);

    /// <summary>
    /// R5-bis, §"Ri-misura": il caso del piano originale mai coperto dal corpus etichettato a mano —
    /// "CU sovrastimata del ~35%" sui 3 fascicoli reali <c>*-incoerenza-cu-busta-*</c> del corpus
    /// realistico (R6). Riusa i campi già estratti dalla resa <c>pulito</c> (report R6-bis già
    /// committato, <c>gpt-4.1-mini</c>) — zero nuove chiamate di estrazione, solo il gate (3
    /// chiamate a <c>gpt-4.1</c>) è nuovo qui. Prima del fix (rubrica con `coerenza-reddito`
    /// unidirezionale) questi 3 fascicoli passavano; dopo il fix devono essere bloccati.
    /// </summary>
    [Fact]
    public async Task Misura_gate_sui_fascicoli_incoerenza_cu_del_corpus_realistico()
    {
        var apiKey = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
        if (string.IsNullOrWhiteSpace(apiKey))
            return; // Nessuna credenziale live disponibile: no-op, come i test Integration.

        var reportPath = Path.Combine(CorpusRealisticoRoot, "reports", "estrazione-realistico.json");
        var reportJson = File.ReadAllText(reportPath);
        var reportEstrazione = JsonSerializer.Deserialize<ReportEstrazioneReale>(reportJson, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidOperationException($"{reportPath} vuoto o non deserializzabile.");

        (string FascicoloId, Platea Platea)[] fascicoli =
        [
            ("05-pensionato-incoerenza-cu-busta-gremese", Platea.PensionatoInps),
            ("12-statale-incoerenza-cu-busta-treves", Platea.DipendentePubblicoNoiPA),
            ("19-privato-incoerenza-cu-busta-mercalli", Platea.DipendentePrivato),
        ];

        var (provider, gate, usageSink) = CostruisciGate(apiKey);
        await using var _ = provider;

        var risultati = new List<RisultatoIncoerenzaCu>();
        foreach (var (fascicoloId, platea) in fascicoli)
        {
            var documentiReali = reportEstrazione.PerDocumento
                .Where(d => d.FascicoloId == fascicoloId && d.Resa == "pulito" && d.Modello == "gpt-4.1-mini" && !d.Rifiutato)
                .ToList();
            Assert.NotEmpty(documentiReali); // il report R6-bis deve contenere questi fascicoli — altrimenti è un problema di dati, non del gate

            var documenti = documentiReali.Select(d => new DocumentoPratica(
                d.Tipo,
                Enum.Parse<TipoDocumento>(d.Tipo),
                $"{d.Tipo}.pdf",
                "pdf",
                d.Campi.Select(c => new CampoEstratto(c.Nome, c.Effettivo, c.Confidence, d.Tipo)).ToList())).ToList();
            var pratica = new Pratica(fascicoloId, TenantId, platea, documenti);

            var indicePrima = usageSink.Conteggio;
            var cronometro = Stopwatch.StartNew();
            var esito = await gate.ValutaAsync(pratica);
            cronometro.Stop();
            var usi = usageSink.Da(indicePrima);
            var costo = GECO.Omni.Pricing.Providers.OpenAi.OpenAiPricing.Get(GiudiceModello)?
                .CalculateUsd(usi.Sum(u => u.InputTokens), usi.Sum(u => u.OutputTokens)) ?? 0m;

            risultati.Add(new RisultatoIncoerenzaCu(
                fascicoloId, esito.Coerente, esito.Incongruenze, esito.Motivazioni, costo, cronometro.ElapsedMilliseconds));
        }

        Directory.CreateDirectory(ReportsDir);
        File.WriteAllText(
            Path.Combine(ReportsDir, "incoerenza-cu-corpus-realistico.json"),
            JsonSerializer.Serialize(
                new
                {
                    descrizione = "R5-bis: verifica che i 3 fascicoli incoerenza-cu-busta del corpus realistico (CU sovrastimata ~35%) siano bloccati dal gate dopo coerenza-reddito bidirezionale.",
                    risultati,
                },
                new JsonSerializerOptions { WriteIndented = true }));

        var nonBloccati = risultati.Where(r => r.Coerente).Select(r => r.FascicoloId).ToList();
        Assert.True(
            nonBloccati.Count == 0,
            $"I fascicoli incoerenza-cu-busta del corpus realistico (CU sovrastimata) devono essere bloccati dal gate: sfuggiti {string.Join(", ", nonBloccati)}");
    }

    private static Pratica CostruisciPratica(ManifestFascicolo fascicolo)
    {
        var documenti = fascicolo.Documenti.Select(d => new DocumentoPratica(
            d.Id,
            Enum.Parse<TipoDocumento>(d.Tipo),
            d.NomeFile,
            "txt",
            LeggiCampi(d))).ToList();

        return new Pratica(fascicolo.Id, TenantId, Platea.DipendentePrivato, documenti);
    }

    private static IReadOnlyList<CampoEstratto> LeggiCampi(ManifestDocumento documento)
    {
        var campi = new List<CampoEstratto>();
        foreach (var proprieta in documento.Campi.EnumerateObject())
        {
            string? valore;
            double confidence = 0.95;
            string? nota = null;

            if (proprieta.Value.ValueKind == JsonValueKind.Object)
            {
                valore = proprieta.Value.TryGetProperty("valore", out var v) ? v.GetString() : null;
                if (proprieta.Value.TryGetProperty("confidence", out var c))
                    confidence = c.GetDouble();
                if (proprieta.Value.TryGetProperty("nota", out var n))
                    nota = n.GetString();
            }
            else
            {
                valore = proprieta.Value.GetString();
            }

            campi.Add(new CampoEstratto(proprieta.Name, valore, confidence, documento.Id, nota));
        }
        return campi;
    }

    private static void ScriviReport(List<RigaReport> righe)
    {
        var incoerenti = righe.Where(r => r.EtichettaIncoerente).ToList();
        var coerenti = righe.Where(r => !r.EtichettaIncoerente).ToList();

        var bloccatiCorrettamente = incoerenti.Count(r => r.VerdettoIncoerente);
        var sfuggiti = incoerenti.Where(r => !r.VerdettoIncoerente).ToList();
        var recall = incoerenti.Count == 0 ? 0d : (double)bloccatiCorrettamente / incoerenti.Count;

        var falsiPositivi = coerenti.Where(r => r.VerdettoIncoerente).ToList();
        var tassoFalsiPositivi = coerenti.Count == 0 ? 0d : (double)falsiPositivi.Count / coerenti.Count;

        // R5-bis, "matrice per categoria": ogni Tipo (tipoIncoerenza per i fascicoli incoerenti,
        // tipoVariazione per i coerenti) è un vocabolario esclusivo dei due gruppi, quindi un
        // group-by su Tipo separa naturalmente recall-per-categoria (righe incoerenti) da
        // 1-tasso-falsi-positivi-per-categoria (righe coerenti) senza bisogno di due tabelle.
        var matricePerCategoria = righe
            .GroupBy(r => r.Tipo ?? "n/d")
            .Select(g => new
            {
                categoria = g.Key,
                etichetta = g.First().EtichettaIncoerente ? "incoerente" : "coerente",
                totale = g.Count(),
                corretti = g.Count(r => r.Corretto),
                tassoCorretto = (double)g.Count(r => r.Corretto) / g.Count(),
            })
            .OrderBy(x => x.etichetta).ThenBy(x => x.categoria)
            .ToList();

        var jsonReport = new
        {
            fascicoli = righe.Count,
            incoerenti = incoerenti.Count,
            coerenti = coerenti.Count,
            recallIncoerenti = recall,
            targetRecall = "~95% (§5.3 A, provvisorio)",
            tassoFalsiPositivi,
            targetFalsiPositivi = "<=5% (§5.3 B, provvisorio; a parita' vince il blocco)",
            costoTotaleUsd = righe.Sum(r => r.CostoUsd),
            latenzaMediaMs = righe.Count > 0 ? righe.Average(r => r.LatenzaMs) : 0,
            latenzaMaxMs = righe.Count > 0 ? righe.Max(r => r.LatenzaMs) : 0,
            inputTokensTotali = righe.Sum(r => r.InputTokens),
            outputTokensTotali = righe.Sum(r => r.OutputTokens),
            matricePerCategoria,
            incoerentiSfuggiti = sfuggiti.Select(r => new { r.FascicoloId, r.Tipo, r.Motivazioni }),
            coerentiSovraBloccati = falsiPositivi.Select(r => new { r.FascicoloId, r.Tipo, r.Incongruenze, r.Motivazioni }),
            perFascicolo = righe.Select(r => new
            {
                r.FascicoloId,
                r.EtichettaIncoerente,
                r.Tipo,
                r.VerdettoIncoerente,
                r.Corretto,
                r.Incongruenze,
                r.Motivazioni,
                r.InputTokens,
                r.OutputTokens,
                r.CostoUsd,
                r.LatenzaMs,
                r.Errore,
            }),
        };

        File.WriteAllText(
            Path.Combine(ReportsDir, "recall-falsi-positivi-coerenza.json"),
            JsonSerializer.Serialize(jsonReport, new JsonSerializerOptions { WriteIndented = true }));

        var md = new StringBuilder();
        md.AppendLine("# Report R5 — recall e falsi positivi del gate di coerenza documentale");
        md.AppendLine();
        md.AppendLine($"Rubrica `cqs-coerenza-documentale`, giudice `{GiudiceModello}`, corpus etichettato di {righe.Count} fascicoli " +
                       $"({incoerenti.Count} incoerenti, {coerenti.Count} coerenti) — `data/cqs-demo/corpus/coerenza/manifest.json`.");
        md.AppendLine();
        md.AppendLine($"- **Recall sugli incoerenti**: **{recall:P1}** ({bloccatiCorrettamente}/{incoerenti.Count} bloccati) — target provvisorio §5.3 A: ~95%, non un gate hard qui.");
        md.AppendLine($"- **Tasso di falsi positivi sui coerenti**: **{tassoFalsiPositivi:P1}** ({falsiPositivi.Count}/{coerenti.Count} bloccati per errore) — target provvisorio §5.3 B: ≤5%, a parità vince il blocco.");
        md.AppendLine($"- Costo totale: ${righe.Sum(r => r.CostoUsd):0.0000} — costo medio per giudizio: ${(righe.Count > 0 ? righe.Sum(r => r.CostoUsd) / righe.Count : 0):0.0000}");
        md.AppendLine($"- Latenza media: {(righe.Count > 0 ? righe.Average(r => r.LatenzaMs) : 0):0} ms (max {(righe.Count > 0 ? righe.Max(r => r.LatenzaMs) : 0)} ms)");
        md.AppendLine();

        md.AppendLine("## Matrice per categoria");
        md.AppendLine();
        md.AppendLine("Per le righe `incoerente`, il tasso è il **recall** di quella categoria; per le righe `coerente` è **1 − tasso di falsi positivi** di quella categoria (quota passata correttamente).");
        md.AppendLine();
        md.AppendLine("| Categoria | Etichetta | Totale | Corretti | Tasso |");
        md.AppendLine("|---|---|---|---|---|");
        foreach (var riga in matricePerCategoria)
            md.AppendLine($"| {riga.categoria} | {riga.etichetta} | {riga.totale} | {riga.corretti} | {riga.tassoCorretto:P1} |");
        md.AppendLine();

        if (sfuggiti.Count > 0)
        {
            md.AppendLine("## Incoerenti sfuggiti (il judge non ha bloccato, avrebbe dovuto)");
            md.AppendLine();
            md.AppendLine("| Fascicolo | Tipo incoerenza | Motivazioni |");
            md.AppendLine("|---|---|---|");
            foreach (var r in sfuggiti)
                md.AppendLine($"| {r.FascicoloId} | {r.Tipo} | {string.Join("; ", r.Motivazioni)} |");
            md.AppendLine();
        }
        else
        {
            md.AppendLine("## Incoerenti sfuggiti");
            md.AppendLine();
            md.AppendLine("Nessuno — tutti i fascicoli incoerenti sono stati bloccati.");
            md.AppendLine();
        }

        if (falsiPositivi.Count > 0)
        {
            md.AppendLine("## Coerenti sovra-bloccati (falsi positivi)");
            md.AppendLine();
            md.AppendLine("| Fascicolo | Tipo variazione | Criterio/i che ha fatto scattare il blocco |");
            md.AppendLine("|---|---|---|");
            foreach (var r in falsiPositivi)
                md.AppendLine($"| {r.FascicoloId} | {r.Tipo} | {string.Join("; ", r.Incongruenze)} |");
            md.AppendLine();
        }
        else
        {
            md.AppendLine("## Coerenti sovra-bloccati (falsi positivi)");
            md.AppendLine();
            md.AppendLine("Nessuno — tutti i fascicoli coerenti sono passati.");
            md.AppendLine();
        }

        md.AppendLine("## Dettaglio per fascicolo");
        md.AppendLine();
        md.AppendLine("| Fascicolo | Etichetta | Tipo | Verdetto | Corretto | Costo USD | Latenza ms |");
        md.AppendLine("|---|---|---|---|---|---|---|");
        foreach (var r in righe)
        {
            var etichetta = r.EtichettaIncoerente ? "incoerente" : "coerente";
            var verdetto = r.VerdettoIncoerente ? "bloccato" : "passa";
            md.AppendLine($"| {r.FascicoloId} | {etichetta} | {r.Tipo} | {verdetto} | {(r.Corretto ? "si" : "NO")} | {r.CostoUsd:0.0000} | {r.LatenzaMs} |");
        }

        File.WriteAllText(Path.Combine(ReportsDir, "recall-falsi-positivi-coerenza.md"), md.ToString());
    }

    private static Manifest LeggiManifest()
    {
        var json = File.ReadAllText(Path.Combine(CorpusRoot, "manifest.json"));
        return JsonSerializer.Deserialize<Manifest>(json, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase })
            ?? throw new InvalidOperationException("manifest.json vuoto o non deserializzabile.");
    }

    private static string TrovaRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "GECO.Omni.Cqs.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? Directory.GetCurrentDirectory();
    }
}
