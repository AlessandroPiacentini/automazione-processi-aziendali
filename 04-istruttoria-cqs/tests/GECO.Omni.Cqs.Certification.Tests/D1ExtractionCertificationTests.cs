using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using GECO.Omni.Abstractions;
using GECO.Omni.Cqs;
using GECO.Omni.Cqs.Certification.Tests.Fakes;
using GECO.Omni.Cqs.Core;
using GECO.Omni.Memory.Documents.Parsers;
using GECO.Omni.Providers.OpenAi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace GECO.Omni.Cqs.Certification.Tests;

/// <summary>
/// R2 di <c>docs/plans/cqs-readiness-e-certificazione.md</c> — §5.5: harness di eval on-demand
/// (<c>Category=Certification</c>, no-op senza <c>OPENAI_API_KEY</c>, stesso pattern dei test
/// <c>Integration</c>) che carica il corpus D1 + ground truth, esegue <see cref="SchemaGuidedDocumentExtractor"/>
/// reale su ogni PDF, e misura accuratezza per campo, costo e latenza. Applica SOLO le soglie di
/// sicurezza §5.3 (zero fallimenti silenziosi) — le soglie di valore (§5.3 B) sono da calibrare sul
/// primo report, non ancora un gate qui.
///
/// <b>ECE (R3, §4.3)</b>: da quando <see cref="SchemaGuidedDocumentExtractor"/> restituisce una
/// confidence composita (validazione di formato + auto-report LLM), questo harness ne misura anche
/// la calibrazione — <see cref="Ece"/> — senza cambiare come viene calcolata l'accuratezza: la
/// confidence "vera" è già quella che arriva su <see cref="CampoEstratto.Confidence"/>, il harness
/// non deve sapere che sotto c'è un layer di validazione in più.
/// </summary>
[Trait("Category", "Certification")]
public class D1ExtractionCertificationTests
{
    private const string OpenAiProviderKey = "openai";

    /// <summary>Modelli confrontati per il ruolo di estrazione — mini (default di produzione) vs il modello pieno già usato per il Judge, per dare un numero reale alla scelta del modello (§7 rischi del piano).</summary>
    private static readonly string[] Modelli = ["gpt-4.1-mini", "gpt-4.1"];

    /// <summary>Campi critici (§5.2/§5.3: netto, CF, quota cedibile, cessioni in corso) — riportati separatamente perché un errore qui pesa più di uno su un campo facoltativo.</summary>
    private static readonly HashSet<string> CampiCritici =
        new(StringComparer.Ordinal) { "CodiceFiscale", "NettoMensile", "QuotaCedibile", "QuotaCedibileAttestata", "CessioniODelegheInCorso" };

    private static readonly string CorpusRoot = Path.Combine(TrovaRepoRoot(), "data", "cqs-demo", "corpus", "D1");
    private static readonly string ReportsDir = Path.Combine(CorpusRoot, "reports");

    private sealed record ManifestVoce(string TipoDocumento, string TipoSlug, string Variante, string Layout, string PdfPath, string GroundTruthPath);
    private sealed record Manifest(string Gradino, string Descrizione, IReadOnlyList<ManifestVoce> Generato);
    private sealed record GroundTruth(string TipoDocumento, string Variante, string NomeFile, string Layout, string Persona, IReadOnlyDictionary<string, string?> CampiAttesi);

    private sealed record CampoConfronto(string Nome, bool Critico, string? Atteso, string? Effettivo, double Confidence, bool Corretto, bool Hallucination);

    private sealed record DocumentoMisurato(
        string TipoDocumento, string Variante, IReadOnlyList<CampoConfronto> Campi,
        int InputTokens, int OutputTokens, decimal CostoUsd, long LatenzaMs,
        bool FallimentoSilenzioso, string? NotaFallimento);

    [Fact]
    public async Task Misura_accuratezza_costo_e_latenza_estrazione_su_corpus_D1()
    {
        var apiKey = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
        if (string.IsNullOrWhiteSpace(apiKey))
            return; // Nessuna credenziale live disponibile: no-op, come i test Integration.

        Directory.CreateDirectory(ReportsDir);
        var manifest = LeggiManifest();

        var loggerFactory = LoggerFactory.Create(b => { });
        var services = new ServiceCollection();
        services.AddSingleton<ILoggerFactory>(loggerFactory);
        var usageSink = new InMemoryUsageSink();
        services.AddSingleton<IAiUsageSink>(usageSink);
        services.AddOpenAiProvider(opts => opts.ApiKey = apiKey, providerKey: OpenAiProviderKey);
        await using var provider = services.BuildServiceProvider();
        var aiClient = provider.GetRequiredKeyedService<IAiResponsesClient>(OpenAiProviderKey);

        var parser = new CompositeDocumentParser(
        [
            new PlainTextDocumentParser(), new MarkdownDocumentParser(), new HtmlDocumentParser(),
            new PdfDocumentParser(), new WordDocumentParser(),
        ]);

        var risultatiPerModello = new Dictionary<string, List<DocumentoMisurato>>();

        foreach (var modello in Modelli)
        {
            var extractor = new SchemaGuidedDocumentExtractor(parser, aiClient, new ExtractionOptions { Model = modello });
            var misurati = new List<DocumentoMisurato>();

            foreach (var voce in manifest.Generato)
            {
                var groundTruth = LeggiGroundTruth(voce);
                var tipo = Enum.Parse<TipoDocumento>(voce.TipoDocumento);

                var indicePrima = usageSink.Conteggio;
                var cronometro = Stopwatch.StartNew();
                IReadOnlyList<CampoEstratto> campi;
                string? notaFallimento = null;
                try
                {
                    await using var stream = File.OpenRead(Path.Combine(CorpusRoot, voce.PdfPath));
                    campi = await extractor.EstraiCampiAsync(stream, tipo, voce.Variante, voce.PdfPath);
                }
                catch (Exception ex)
                {
                    campi = [];
                    notaFallimento = $"Eccezione durante l'estrazione: {ex.GetType().Name}: {ex.Message}";
                }
                cronometro.Stop();

                var usi = usageSink.Da(indicePrima);
                var inputTok = usi.Sum(u => u.InputTokens);
                var outputTok = usi.Sum(u => u.OutputTokens);
                var costo = GECO.Omni.Pricing.Providers.OpenAi.OpenAiPricing.Get(modello)?.CalculateUsd(inputTok, outputTok) ?? 0m;

                var fallimentoSilenzioso = notaFallimento is null && campi.Count == 0;
                notaFallimento ??= fallimentoSilenzioso
                    ? "Estrazione ha restituito zero campi senza eccezione (fallimento silenzioso, soglia di sicurezza §5.3)."
                    : null;

                var confronti = ConfrontaCampi(tipo, groundTruth.CampiAttesi, campi);

                misurati.Add(new DocumentoMisurato(
                    voce.TipoDocumento, voce.Variante, confronti,
                    inputTok, outputTok, costo, cronometro.ElapsedMilliseconds,
                    fallimentoSilenzioso, notaFallimento));
            }

            risultatiPerModello[modello] = misurati;
            ScriviReportModello(modello, misurati);
        }

        ScriviReportConfronto(risultatiPerModello);

        var fallimentiSilenziosi = risultatiPerModello
            .SelectMany(kv => kv.Value.Where(d => d.FallimentoSilenzioso).Select(d => $"{kv.Key}/{d.Variante}"))
            .ToList();

        Assert.True(
            fallimentiSilenziosi.Count == 0,
            $"Soglia di sicurezza §5.3 violata (zero fallimenti silenziosi, assoluto): {string.Join(", ", fallimentiSilenziosi)}");
    }

    private static List<CampoConfronto> ConfrontaCampi(
        TipoDocumento tipo, IReadOnlyDictionary<string, string?> attesi, IReadOnlyList<CampoEstratto> campi)
    {
        var risultato = new List<CampoConfronto>();
        foreach (var schema in DocumentExtractionSchemas.PerTipo(tipo))
        {
            var atteso = attesi.GetValueOrDefault(schema.Nome);
            var campo = campi.FirstOrDefault(c => c.Nome == schema.Nome);
            var effettivo = campo?.Valore;

            var attesoNorm = Normalizza(atteso);
            var effettivoNorm = Normalizza(effettivo);
            var corretto = attesoNorm == effettivoNorm;
            var hallucination = atteso is null && !string.IsNullOrWhiteSpace(effettivo);

            risultato.Add(new CampoConfronto(
                schema.Nome, CampiCritici.Contains(schema.Nome), atteso, effettivo,
                campo?.Confidence ?? 0d, corretto, hallucination));
        }
        return risultato;
    }

    /// <summary>Match normalizzato (§5.2): spazi, formati numerici (virgola/punto decimale, migliaia), date, maiuscole.</summary>
    private static string? Normalizza(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var s = raw.Trim();

        if (decimal.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var d1))
            return d1.ToString("0.00", CultureInfo.InvariantCulture);

        var stileItaliano = s.Replace(".", "").Replace(",", ".");
        if (decimal.TryParse(stileItaliano, NumberStyles.Any, CultureInfo.InvariantCulture, out var d2))
            return d2.ToString("0.00", CultureInfo.InvariantCulture);

        if (DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
            return dt.ToString("yyyy-MM-dd");

        return Regex.Replace(s, @"\s+", " ").Trim().ToUpperInvariant();
    }

    private static void ScriviReportModello(string modello, List<DocumentoMisurato> documenti)
    {
        var slug = modello.Replace(".", "-");
        var tuttiICampi = documenti.SelectMany(d => d.Campi).ToList();
        var critici = tuttiICampi.Where(c => c.Critico).ToList();
        var perTipo = documenti.GroupBy(d => d.TipoDocumento)
            .ToDictionary(g => g.Key, g => Accuratezza(g.SelectMany(d => d.Campi)));

        var jsonReport = new
        {
            modello,
            documenti = documenti.Count,
            accuratezzaGlobale = Accuratezza(tuttiICampi),
            accuratezzaCampiCritici = Accuratezza(critici),
            ece = Ece(tuttiICampi),
            tassoHallucinationSuCampiAssenti = TassoHallucination(tuttiICampi),
            accuratezzaPerTipo = perTipo,
            costoTotaleUsd = documenti.Sum(d => d.CostoUsd),
            latenzaMediaMs = documenti.Count > 0 ? documenti.Average(d => d.LatenzaMs) : 0,
            latenzaMaxMs = documenti.Count > 0 ? documenti.Max(d => d.LatenzaMs) : 0,
            inputTokensTotali = documenti.Sum(d => d.InputTokens),
            outputTokensTotali = documenti.Sum(d => d.OutputTokens),
            fallimentiSilenziosi = documenti.Where(d => d.FallimentoSilenzioso).Select(d => d.Variante).ToList(),
            perDocumento = documenti.Select(d => new
            {
                d.TipoDocumento,
                d.Variante,
                accuratezza = Accuratezza(d.Campi),
                d.InputTokens,
                d.OutputTokens,
                d.CostoUsd,
                d.LatenzaMs,
                d.FallimentoSilenzioso,
                d.NotaFallimento,
                campi = d.Campi.Select(c => new { c.Nome, c.Critico, c.Atteso, c.Effettivo, c.Confidence, c.Corretto, c.Hallucination }),
            }),
        };

        File.WriteAllText(
            Path.Combine(ReportsDir, $"certification-report-{slug}.json"),
            JsonSerializer.Serialize(jsonReport, new JsonSerializerOptions { WriteIndented = true }));

        var md = new StringBuilder();
        md.AppendLine($"# Report di certificazione D1 — modello `{modello}`");
        md.AppendLine();
        md.AppendLine($"- Documenti valutati: {documenti.Count}");
        md.AppendLine($"- Accuratezza globale (tutti i campi): **{Accuratezza(tuttiICampi):P1}**");
        md.AppendLine($"- Accuratezza campi critici (CF, netto, quota cedibile, cessioni in corso): **{Accuratezza(critici):P1}**");
        md.AppendLine($"- ECE (calibrazione confidence, target §5.3 B ≤ 0.10): **{Ece(tuttiICampi):0.000}**");
        md.AppendLine($"- Tasso hallucination su campi assenti dal ground truth: {TassoHallucination(tuttiICampi):P1}");
        md.AppendLine($"- Costo totale stimato: ${documenti.Sum(d => d.CostoUsd):0.0000}");
        md.AppendLine($"- Latenza media: {(documenti.Count > 0 ? documenti.Average(d => d.LatenzaMs) : 0):0} ms (max {(documenti.Count > 0 ? documenti.Max(d => d.LatenzaMs) : 0) } ms)");
        md.AppendLine($"- Fallimenti silenziosi: {documenti.Count(d => d.FallimentoSilenzioso)} (soglia di sicurezza §5.3: deve essere 0)");
        md.AppendLine();
        md.AppendLine("## Accuratezza per tipo documento");
        md.AppendLine();
        md.AppendLine("| Tipo | Accuratezza |");
        md.AppendLine("|---|---|");
        foreach (var (tipo, acc) in perTipo.OrderBy(kv => kv.Key))
            md.AppendLine($"| {tipo} | {acc:P1} |");
        md.AppendLine();
        md.AppendLine("## Dettaglio per documento");
        md.AppendLine();
        md.AppendLine("| Variante | Accuratezza | Costo USD | Latenza ms | Note |");
        md.AppendLine("|---|---|---|---|---|");
        foreach (var d in documenti)
            md.AppendLine($"| {d.Variante} | {Accuratezza(d.Campi):P1} | {d.CostoUsd:0.0000} | {d.LatenzaMs} | {d.NotaFallimento ?? ""} |");

        File.WriteAllText(Path.Combine(ReportsDir, $"certification-report-{slug}.md"), md.ToString());
    }

    private static void ScriviReportConfronto(Dictionary<string, List<DocumentoMisurato>> perModello)
    {
        var md = new StringBuilder();
        md.AppendLine("# Confronto modelli — estrazione documentale su corpus D1");
        md.AppendLine();
        md.AppendLine("Soglie applicate: solo §5.3 A (zero fallimenti silenziosi, assoluto). Le soglie di");
        md.AppendLine("valore §5.3 B sono da calibrare su questo primo report, non ancora un gate.");
        md.AppendLine();
        md.AppendLine("| Modello | Acc. globale | Acc. campi critici | ECE | Costo totale USD | Latenza media ms | Fallimenti silenziosi |");
        md.AppendLine("|---|---|---|---|---|---|---|");
        foreach (var (modello, documenti) in perModello)
        {
            var tutti = documenti.SelectMany(d => d.Campi).ToList();
            var critici = tutti.Where(c => c.Critico).ToList();
            md.AppendLine(
                $"| {modello} | {Accuratezza(tutti):P1} | {Accuratezza(critici):P1} | {Ece(tutti):0.000} | " +
                $"{documenti.Sum(d => d.CostoUsd):0.0000} | {(documenti.Count > 0 ? documenti.Average(d => d.LatenzaMs) : 0):0} | " +
                $"{documenti.Count(d => d.FallimentoSilenzioso)} |");
        }

        File.WriteAllText(Path.Combine(ReportsDir, "certification-report-confronto-modelli.md"), md.ToString());
    }

    private static double Accuratezza(IEnumerable<CampoConfronto> campi)
    {
        var lista = campi.ToList();
        return lista.Count == 0 ? 0 : (double)lista.Count(c => c.Corretto) / lista.Count;
    }

    /// <summary>
    /// Expected Calibration Error (§4.3, R3): raggruppa i campi in 10 bin per confidence, e per
    /// ciascun bin confronta la confidence media con la frazione di campi effettivamente corretti —
    /// una confidence "di cui fidarsi" ha ECE basso (quando dice 0.9 di sicurezza, ha ragione circa
    /// il 90% delle volte). Target provvisorio del piano: ECE ≤ 0.10.
    /// </summary>
    private static double Ece(IEnumerable<CampoConfronto> campi, int numeroBin = 10)
    {
        var lista = campi.ToList();
        if (lista.Count == 0) return 0;

        var bin = new (int Conteggio, double SommaConfidence, int Corretti)[numeroBin];
        foreach (var c in lista)
        {
            var indice = Math.Clamp((int)(c.Confidence * numeroBin), 0, numeroBin - 1);
            var (conteggio, sommaConfidence, corretti) = bin[indice];
            bin[indice] = (conteggio + 1, sommaConfidence + c.Confidence, corretti + (c.Corretto ? 1 : 0));
        }

        var ece = 0d;
        foreach (var (conteggio, sommaConfidence, corretti) in bin)
        {
            if (conteggio == 0) continue;
            var confidenzaMedia = sommaConfidence / conteggio;
            var accuratezzaMedia = (double)corretti / conteggio;
            ece += (double)conteggio / lista.Count * Math.Abs(confidenzaMedia - accuratezzaMedia);
        }
        return ece;
    }

    private static double TassoHallucination(IEnumerable<CampoConfronto> campi)
    {
        var lista = campi.Where(c => c.Atteso is null).ToList();
        return lista.Count == 0 ? 0 : (double)lista.Count(c => c.Hallucination) / lista.Count;
    }

    private static Manifest LeggiManifest()
    {
        var json = File.ReadAllText(Path.Combine(CorpusRoot, "manifest.json"));
        return JsonSerializer.Deserialize<Manifest>(json) ?? throw new InvalidOperationException("manifest.json vuoto o non deserializzabile.");
    }

    private static GroundTruth LeggiGroundTruth(ManifestVoce voce)
    {
        var json = File.ReadAllText(Path.Combine(CorpusRoot, voce.GroundTruthPath));
        return JsonSerializer.Deserialize<GroundTruth>(json)
            ?? throw new InvalidOperationException($"{voce.GroundTruthPath} vuoto o non deserializzabile.");
    }

    private static string TrovaRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "GECO.Omni.Cqs.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? Directory.GetCurrentDirectory();
    }
}
