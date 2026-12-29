using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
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
/// R6: misura reale (non tuning) dell'estrazione
/// su <c>data/cqs-demo/corpus/realistico/cqs-corpus/</c> — 25 fascicoli dopo il consolidamento dataset
/// (<c>cqs-task-consolidamento-dataset.md</c>, erano 21 in R6/R6-bis), 3 rese per documento
/// (<c>.pdf</c> pulito, <c>.scan.jpg</c> scansione, <c>.foto.jpg</c> foto smartphone) — conteggio
/// esatto verificato dinamicamente contro il manifest e il disco, non hardcoded (vedi
/// <see cref="Corpus_realistico_si_carica_e_tutte_le_rese_esistono_su_disco"/>), per non andare
/// stale quando il corpus cresce ancora. A differenza del corpus D1 (PDF puliti sintetici da zero) o di
/// <c>corpus/coerenza</c> (campi già strutturati, nessuna estrazione), qui i documenti hanno forma
/// reale con ground truth <c>.gt.json</c> i cui nomi campo sono ESATTAMENTE quelli di
/// <see cref="DocumentExtractionSchemas.PerTipo"/> — confronto diretto, nessun mapping.
///
/// <c>[Trait("Category", "Certification")]</c>, no-op senza <c>OPENAI_API_KEY</c> (solo da variabile
/// d'ambiente — mai in codice/log/commit).
///
/// <b>R6-bis</b>: 3 correzioni dai gap misurati in
/// R6 — disambiguazione dello schema + regola di plausibilità su <c>TfrMaturato</c> (Fix 1, in
/// <c>DocumentExtractionSchemas</c>/<c>FieldFormatValidator</c>, non qui), gate qualità reso robusto
/// al gradiente di illuminazione (Fix 2, in <c>QualitaImmagine</c>, non qui), e il confronto per
/// campo di QUESTO harness portato da "contiene a soglia di lunghezza" a "match per token" (Fix 3,
/// vedi <see cref="Corrispondono"/>). Rubrica del giudice non toccata (R5, task separato).
/// </summary>
[Trait("Category", "Certification")]
public class RealisticoExtractionCertificationTests
{
    private const string OpenAiProviderKey = "openai";
    private const string ModelloDefault = "gpt-4.1-mini";
    private const string ModelloAvanzato = "gpt-4.1";

    /// <summary>Documenti "difficili" per l'A/B opzionale (§5 del task) — layout densi, più falsi amici numerici.</summary>
    private static readonly string[] TipiDifficiliAB = ["BustaPaga", "ObisM", "CertificatoStipendioQuotaCedibile"];

    /// <summary>Soglia HIL (§4.3/§4.4 del piano principale): stesso default di produzione, non ritarata qui.</summary>
    private const double SogliaHil = 0.7;

    private static string CorpusRoot()
    {
        var custom = Environment.GetEnvironmentVariable("CQS_R6_CORPUS_PATH");
        return string.IsNullOrWhiteSpace(custom)
            ? Path.Combine(TrovaRepoRoot(), "data", "cqs-demo", "corpus", "realistico", "cqs-corpus")
            : custom;
    }

    // "artifacts/" (nome suggerito dal task) è nel .gitignore di root come output di build/pack —
    // per poter committare il report senza forzare l'ignore, si usa la stessa convenzione già in uso
    // per D1/D3/D4/coerenza: reports/ dentro il corpus.
    private static string ReportsDir() => Path.Combine(CorpusRoot(), "reports");

    private sealed record ManifestDocumentoVoce(
        [property: JsonPropertyName("tipo")] string Tipo,
        [property: JsonPropertyName("html")] string Html,
        [property: JsonPropertyName("ground_truth")] string GroundTruth,
        [property: JsonPropertyName("degrada_forte")] bool DegradaForte);

    private sealed record ManifestFascicolo(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("platea")] string Platea,
        [property: JsonPropertyName("variante")] string Variante,
        [property: JsonPropertyName("titolare")] string Titolare,
        [property: JsonPropertyName("codice_fiscale")] string CodiceFiscale,
        [property: JsonPropertyName("idoneo_atteso")] bool IdoneoAtteso,
        [property: JsonPropertyName("note")] string? Note,
        [property: JsonPropertyName("documenti")] IReadOnlyList<ManifestDocumentoVoce> Documenti);

    private sealed record Manifest(
        [property: JsonPropertyName("generato")] string Generato,
        [property: JsonPropertyName("seed")] int Seed,
        [property: JsonPropertyName("fascicoli")] IReadOnlyList<ManifestFascicolo> Fascicoli);

    private sealed record CampoConfronto(
        string Nome, bool Obbligatorio, string? Atteso, string? Effettivo, double Confidence,
        bool Corretto, bool Estratto, bool Coperto, bool Hil, bool Hallucination);

    private sealed record DocumentoMisurato(
        string FascicoloId, string Platea, string Variante, string Tipo, string Resa, string Modello,
        IReadOnlyList<CampoConfronto> Campi, int InputTokens, int OutputTokens, decimal CostoUsd, long LatenzaMs,
        bool Rifiutato, bool RifiutatoDaGate, string? NotaFallimento);

    private sealed record RigaRifiutato(string FascicoloId, string Tipo, string Resa, bool RifiutatoDaGate, string? NotaFallimento);

    /// <summary>
    /// Sanity check deterministico (nessuna chiave, nessuna chiamata LLM): il manifest è
    /// auto-consistente con la struttura reale su disco (un <c>fascicolo.json</c> per cartella
    /// fascicolo, tanti quanti i fascicoli dichiarati — non un numero fisso: il corpus è cresciuto
    /// da 21 a 25 fascicoli dopo R6/R6-bis, un conteggio hardcoded sarebbe andato stale di nuovo),
    /// ogni <see cref="TipoDocumento"/> del manifest esiste nel dominio, e ogni documento ha davvero
    /// le 4 rese sul disco (.pdf/.scan.jpg/.foto.jpg/.gt.json) con un ground truth JSON valido —
    /// separa gli errori di corpus/percorsi dagli errori di estrazione, che richiedono
    /// <c>OPENAI_API_KEY</c>.
    /// </summary>
    [Fact]
    public void Corpus_realistico_si_carica_e_tutte_le_rese_esistono_su_disco()
    {
        var corpusRoot = CorpusRoot();
        var manifest = LeggiManifest(corpusRoot);

        var fascicoliSuDisco = Directory.GetFiles(corpusRoot, "fascicolo.json", SearchOption.AllDirectories).Length;
        Assert.True(manifest.Fascicoli.Count > 0, "Il manifest non deve essere vuoto.");
        Assert.Equal(fascicoliSuDisco, manifest.Fascicoli.Count);

        var documentiTotali = manifest.Fascicoli.Sum(f => f.Documenti.Count);
        Assert.True(documentiTotali > 0, "Il manifest deve elencare almeno un documento.");

        foreach (var fascicolo in manifest.Fascicoli)
        {
            var dir = Path.Combine(corpusRoot, fascicolo.Id);
            Assert.True(Directory.Exists(dir), $"Cartella fascicolo mancante: {dir}");

            foreach (var doc in fascicolo.Documenti)
            {
                Assert.True(Enum.TryParse<TipoDocumento>(doc.Tipo, out _), $"TipoDocumento sconosciuto: {doc.Tipo} ({fascicolo.Id})");

                foreach (var estensione in new[] { ".pdf", ".scan.jpg", ".foto.jpg" })
                {
                    var path = Path.Combine(dir, doc.Tipo + estensione);
                    Assert.True(File.Exists(path), $"Resa mancante: {path}");
                }

                var gtPath = Path.Combine(dir, doc.GroundTruth);
                Assert.True(File.Exists(gtPath), $"Ground truth mancante: {gtPath}");
                using var gt = JsonDocument.Parse(File.ReadAllText(gtPath));
                Assert.Equal(JsonValueKind.Object, gt.RootElement.ValueKind);
            }
        }
    }

    /// <summary>
    /// Sanity check deterministico del Fix 3 (nessuna chiave, nessuna chiamata LLM): i casi reali
    /// misurati in R6 che il confronto "contiene a soglia di lunghezza" mancava.
    /// </summary>
    [Theory]
    [InlineData("PREMORIENZA E RISCHIO IMPIEGO", "PREMORIENZA (CASO MORTE) E RISCHIO IMPIEGO (PERDITA DEL POSTO DI LAVORO)", true)] // inserti in mezzo
    [InlineData("VITA 60% - IMPIEGO 40%", "VITA 60% — IMPIEGO 40%", true)] // trattino diverso (em-dash)
    [InlineData("VITA 60% - IMPIEGO 40%", "VITA 60% -- IMPIEGO 40%", true)] // doppio trattino
    [InlineData("QUADRO", "QUADRO - LIV. 3", true)] // suffisso legittimo, campo breve
    [InlineData("FIRENZE", "FIRENZE (GE)", true)] // suffisso legittimo, campo breve
    [InlineData("CHIMICI", "CCNL CHIMICI", true)] // prefisso legittimo
    [InlineData("PRESTITALIA S.P.A.", "PRESTITALIA S.P.A", true)] // punto finale mancante
    [InlineData("TEMPO INDETERMINATO", "TEMPO DETERMINATO", false)] // davvero un valore diverso, non contesto in più
    [InlineData("QUADRO", "IMPIEGATO", false)] // davvero un valore diverso
    public void Corrispondono_per_token_gestisce_inserti_trattini_e_prefissi_su_campi_di_testo(string atteso, string effettivo, bool attesoMatch)
    {
        Assert.Equal(attesoMatch, Corrispondono(atteso, effettivo, "string", "CampoDiTesto"));
    }

    [Fact]
    public void Corrispondono_resta_esatto_su_codice_fiscale_e_iban_anche_se_tipo_dichiarato_stringa()
    {
        Assert.False(Corrispondono("RSSMRA80A01H501X", "RSSMRA80A01H501Y", "string", "CodiceFiscale"));
        Assert.False(Corrispondono("IT60X0542811101000000123456", "IT60X0542811101000000123457", "string", "IbanErogazione"));
    }

    [Fact]
    public async Task Misura_estrazione_su_corpus_realistico_179_documenti_3_rese()
    {
        var apiKey = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
        if (string.IsNullOrWhiteSpace(apiKey))
            return; // Nessuna credenziale live disponibile: no-op, come i test Integration.

        var corpusRoot = CorpusRoot();
        var reportsDir = ReportsDir();
        Directory.CreateDirectory(reportsDir);
        var manifest = LeggiManifest(corpusRoot);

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

        var estrattoreTestoMini = new SchemaGuidedDocumentExtractor(parser, aiClient, new ExtractionOptions { Model = ModelloDefault });
        var estrattoreVisionMini = new VisionDocumentExtractor(aiClient, new ExtractionOptions { Model = ModelloDefault });
        var estrattoreTestoAvanzato = new SchemaGuidedDocumentExtractor(parser, aiClient, new ExtractionOptions { Model = ModelloAvanzato });
        var estrattoreVisionAvanzato = new VisionDocumentExtractor(aiClient, new ExtractionOptions { Model = ModelloAvanzato });

        var misurati = new List<DocumentoMisurato>();

        // Log di avanzamento (una riga per documento/resa, flush immediato): la corsa completa dura
        // decine di minuti e non produce nessun altro segnale osservabile finché non finisce (il
        // report si scrive solo alla fine) — senza questo, "il processo esiste ancora" è l'unico
        // modo di sapere se è bloccato o solo lento. Su file, non su Console: l'host di test
        // bufferizza l'output della console fino a fine esecuzione, un file scritto e flushato ad
        // ogni riga resta leggibile in tempo reale con un semplice tail.
        var progressoPath = Path.Combine(reportsDir, "progress.log");
        File.WriteAllText(progressoPath, "");
        var totaleObbligatorio = manifest.Fascicoli.Sum(f => f.Documenti.Count) * 3;
        var indiceProgresso = 0;
        void LogProgresso(string voce)
        {
            indiceProgresso++;
            File.AppendAllText(progressoPath, $"{indiceProgresso}/{totaleObbligatorio}\t{voce}\n");
        }

        // Passata obbligatoria: tutti i documenti del manifest, tutte e 3 le rese, gpt-4.1-mini (§5 del task).
        foreach (var fascicolo in manifest.Fascicoli)
        {
            var dir = Path.Combine(corpusRoot, fascicolo.Id);
            foreach (var doc in fascicolo.Documenti)
            {
                var tipo = Enum.Parse<TipoDocumento>(doc.Tipo);
                using var gt = LeggiGroundTruth(Path.Combine(dir, doc.GroundTruth));

                foreach (var resa in new[] { "pulito", "scan", "foto" })
                {
                    var (estensione, extractor) = resa switch
                    {
                        "pulito" => (".pdf", (IDocumentExtractor)estrattoreTestoMini),
                        "scan" => (".scan.jpg", (IDocumentExtractor)estrattoreVisionMini),
                        "foto" => (".foto.jpg", (IDocumentExtractor)estrattoreVisionMini),
                        _ => throw new InvalidOperationException($"Resa non gestita: {resa}"),
                    };

                    var misurato = await EstraiEMisura(
                        usageSink, extractor, dir, doc.Tipo, estensione, tipo, gt,
                        fascicolo.Id, fascicolo.Platea, fascicolo.Variante, resa, ModelloDefault);
                    misurati.Add(misurato);
                    LogProgresso($"{fascicolo.Id}/{doc.Tipo}/{resa}\trifiutato={misurato.Rifiutato}\tcostoTotaleUsd={misurati.Sum(m => m.CostoUsd):0.0000}");
                }
            }
        }

        // A/B opzionale (§5): documenti difficili (BustaPaga, ObisM, CertificatoStipendioQuotaCedibile)
        // in resa foto — l'intersezione tipo-difficile × resa-più-difficile, con gpt-4.1 pieno.
        // Ambito volutamente ristretto (non tutti i tipi × tutte le rese) per tenere il costo/tempo
        // dell'opzionale proporzionato: risponde comunque alla domanda "vale la pena il modello pieno
        // sui casi più duri?" con numeri reali, non un'estensione generale a tutto il corpus.
        var misuratiAB = new List<DocumentoMisurato>();
        foreach (var fascicolo in manifest.Fascicoli)
        {
            var dir = Path.Combine(corpusRoot, fascicolo.Id);
            foreach (var doc in fascicolo.Documenti.Where(d => TipiDifficiliAB.Contains(d.Tipo)))
            {
                var tipo = Enum.Parse<TipoDocumento>(doc.Tipo);
                using var gt = LeggiGroundTruth(Path.Combine(dir, doc.GroundTruth));

                var misurato = await EstraiEMisura(
                    usageSink, estrattoreVisionAvanzato, dir, doc.Tipo, ".foto.jpg", tipo, gt,
                    fascicolo.Id, fascicolo.Platea, fascicolo.Variante, "foto", ModelloAvanzato);
                misuratiAB.Add(misurato);
                File.AppendAllText(progressoPath, $"A/B {misuratiAB.Count}\t{fascicolo.Id}/{doc.Tipo}/foto/{ModelloAvanzato}\trifiutato={misurato.Rifiutato}\n");
            }
        }

        var tutti = misurati.Concat(misuratiAB).ToList();
        ScriviReport(reportsDir, manifest, misurati, misuratiAB);

        // Assert 1 (§4/§criteri di accettazione): il gate qualità deve rifiutare le foto bassa-qualità.
        var attesiRifiutoGate = manifest.Fascicoli
            .SelectMany(f => f.Documenti.Where(d => d.DegradaForte).Select(d => (FascicoloId: f.Id, d.Tipo)))
            .ToList();
        var gateMancati = attesiRifiutoGate
            .Where(t => misurati.FirstOrDefault(m =>
                m.FascicoloId == t.FascicoloId && m.Tipo == t.Tipo && m.Resa == "foto" && m.Modello == ModelloDefault)
                is not { Rifiutato: true, RifiutatoDaGate: true })
            .Select(t => $"{t.FascicoloId}/{t.Tipo}")
            .ToList();

        // Assert 2 (§4/§criteri di accettazione): su BustaPaga, NettoMensile deve essere il netto a
        // pagare della ground truth, non un falso amico (Imponibile IRPEF/previdenziale) — verificato
        // sulla resa pulita (.pdf), dove il testo è pulito e non c'è scusante per una lettura sbagliata.
        var nettoSbagliati = misurati
            .Where(m => m.Tipo == "BustaPaga" && m.Resa == "pulito" && m.Modello == ModelloDefault)
            .Select(m => (m.FascicoloId, Campo: m.Campi.FirstOrDefault(c => c.Nome == "NettoMensile")))
            .Where(x => x.Campo is not { Corretto: true })
            .Select(x => $"{x.FascicoloId} (letto: {x.Campo?.Effettivo ?? "null"}, atteso: {x.Campo?.Atteso ?? "null"})")
            .ToList();

        Assert.True(
            gateMancati.Count == 0,
            $"Il gate qualità deve rifiutare tutte le foto bassa-qualità (degrada_forte): mancati {string.Join(", ", gateMancati)}");
        Assert.True(
            nettoSbagliati.Count == 0,
            $"NettoMensile su BustaPaga (resa pulita) deve essere il netto a pagare della ground truth, non un falso amico: sbagliati su {string.Join(", ", nettoSbagliati)}");
    }

    private static async Task<DocumentoMisurato> EstraiEMisura(
        InMemoryUsageSink usageSink, IDocumentExtractor extractor, string dir, string tipoSlug, string estensione,
        TipoDocumento tipo, JsonDocument gt, string fascicoloId, string platea, string variante, string resa, string modello)
    {
        var filePath = Path.Combine(dir, tipoSlug + estensione);
        var nomeFile = tipoSlug + estensione;
        var documentoFonteId = $"{fascicoloId}:{tipoSlug}:{resa}:{modello}";

        var indicePrima = usageSink.Conteggio;
        var cronometro = Stopwatch.StartNew();
        IReadOnlyList<CampoEstratto> campi = [];
        string? notaFallimento = null;
        var rifiutato = false;
        var rifiutatoDaGate = false;
        try
        {
            await using var stream = File.OpenRead(filePath);
            campi = await extractor.EstraiCampiAsync(stream, tipo, documentoFonteId, nomeFile);
        }
        catch (DocumentoIlleggibileException ex)
        {
            rifiutato = true;
            rifiutatoDaGate = ex.Message.Contains("qualità insufficiente", StringComparison.OrdinalIgnoreCase);
            notaFallimento = ex.Message;
        }
        catch (Exception ex)
        {
            notaFallimento = $"Eccezione durante l'estrazione: {ex.GetType().Name}: {ex.Message}";
        }
        cronometro.Stop();

        var usi = usageSink.Da(indicePrima);
        var inputTok = usi.Sum(u => u.InputTokens);
        var outputTok = usi.Sum(u => u.OutputTokens);
        var costo = GECO.Omni.Pricing.Providers.OpenAi.OpenAiPricing.Get(modello)?.CalculateUsd(inputTok, outputTok) ?? 0m;

        var confronti = ConfrontaCampi(tipo, gt, campi);

        return new DocumentoMisurato(
            fascicoloId, platea, variante, tipoSlug, resa, modello, confronti,
            inputTok, outputTok, costo, cronometro.ElapsedMilliseconds, rifiutato, rifiutatoDaGate, notaFallimento);
    }

    private static List<CampoConfronto> ConfrontaCampi(TipoDocumento tipo, JsonDocument gt, IReadOnlyList<CampoEstratto> campi)
    {
        var risultato = new List<CampoConfronto>();
        foreach (var schema in DocumentExtractionSchemas.PerTipo(tipo))
        {
            var attesoGrezzo = gt.RootElement.TryGetProperty(schema.Nome, out var el) ? GrezzoDaJson(el) : null;
            var campo = campi.FirstOrDefault(c => c.Nome == schema.Nome);
            var effettivoGrezzo = campo?.Valore;

            var attesoNorm = Normalizza(attesoGrezzo, schema.Tipo, schema.Nome);
            var effettivoNorm = Normalizza(effettivoGrezzo, schema.Tipo, schema.Nome);
            var corretto = Corrispondono(attesoNorm, effettivoNorm, schema.Tipo, schema.Nome);
            var hallucination = attesoNorm is null && !string.IsNullOrWhiteSpace(effettivoNorm);
            var estratto = campo is not null;
            var coperto = !string.IsNullOrWhiteSpace(effettivoGrezzo);
            var confidence = campo?.Confidence ?? 0d;
            var hil = estratto && confidence < SogliaHil;

            risultato.Add(new CampoConfronto(
                schema.Nome, schema.Obbligatorio, attesoNorm, effettivoNorm, confidence,
                corretto, estratto, coperto, hil, hallucination));
        }
        return risultato;
    }

    /// <summary>
    /// R6-bis Fix 3: match ESATTO su numeri/date/
    /// codici (CF, IBAN — un identificatore diverso è un errore vero, non contesto in più) e match
    /// PER TOKEN (case/accento-insensitive, la normalizzazione l'ha già fatto) sugli altri campi di
    /// testo — non più un "contiene" a soglia di lunghezza (misurato insufficiente in R6: non
    /// catturava testo con inserti in mezzo come `Coperture`, né trattini diversi come
    /// `RipartizionePremio`, né campi brevi con prefisso/suffisso legittimo come `Qualifica`/`Ccnl`/
    /// `LuogoNascita`). Il modello ha "ragione" quando i token del valore atteso sono un
    /// sottoinsieme di quelli letti (ha aggiunto contesto) o viceversa — non quando i token
    /// differiscono (un valore diverso, non solo più/meno dettagliato).
    /// </summary>
    private static bool Corrispondono(string? atteso, string? effettivo, string tipoSchema, string nomeCampo)
    {
        if (atteso is null) return effettivo is null;
        if (effettivo is null) return false;
        if (atteso == effettivo) return true;
        if (tipoSchema != "string" || EIdentificativo(nomeCampo)) return false;

        var tokenAtteso = Tokenizza(atteso);
        var tokenEffettivo = Tokenizza(effettivo);
        return tokenAtteso.Count > 0 && tokenEffettivo.Count > 0 &&
               (tokenAtteso.IsSubsetOf(tokenEffettivo) || tokenEffettivo.IsSubsetOf(tokenAtteso));
    }

    /// <summary>CF/IBAN restano match esatto (già normalizzati upper+trim/senza spazi): un identificatore sbagliato non è "contesto in più".</summary>
    private static bool EIdentificativo(string nomeCampo) =>
        nomeCampo is "CodiceFiscale" or "CodiceFiscaleSostituto" || nomeCampo.Contains("Iban", StringComparison.Ordinal);

    private static HashSet<string> Tokenizza(string valoreNormalizzato) =>
        Regex.Matches(valoreNormalizzato, @"[\p{L}\p{N}]+").Select(m => m.Value).ToHashSet(StringComparer.Ordinal);

    private static string? GrezzoDaJson(JsonElement el) => el.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        JsonValueKind.String => el.GetString(),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        _ => el.GetRawText(),
    };

    /// <summary>
    /// Confronto normalizzato per campo (§3 del task), guidato dal <c>Tipo</c> di
    /// <see cref="CampoSchema"/> ("decimal"/"date"/"string") invece di un parsing "prova tutto" alla
    /// cieca come in D1 — qui lo schema dice esplicitamente cosa aspettarsi, e regole dedicate per CF
    /// (upper+trim) e IBAN (rimozione spazi+upper) sui campi che li portano nel nome.
    /// </summary>
    private static string? Normalizza(string? raw, string tipoSchema, string nomeCampo)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var s = raw.Trim();

        if (tipoSchema == "decimal")
        {
            if (decimal.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var d1) && !s.Contains(','))
                return d1.ToString("0.00", CultureInfo.InvariantCulture);
            var stileItaliano = s.Replace(".", "").Replace(",", ".");
            if (decimal.TryParse(stileItaliano, NumberStyles.Any, CultureInfo.InvariantCulture, out var d2))
                return d2.ToString("0.00", CultureInfo.InvariantCulture);
            if (decimal.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var d3))
                return d3.ToString("0.00", CultureInfo.InvariantCulture);
            return RimuoviAccenti(s).ToUpperInvariant();
        }

        if (tipoSchema == "date")
        {
            string[] formati = ["dd/MM/yyyy", "d/M/yyyy", "yyyy-MM-dd", "dd-MM-yyyy"];
            if (DateTime.TryParseExact(s, formati, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt1))
                return dt1.ToString("yyyy-MM-dd");
            if (DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt2))
                return dt2.ToString("yyyy-MM-dd");
            return RimuoviAccenti(s).ToUpperInvariant();
        }

        if (nomeCampo is "CodiceFiscale" or "CodiceFiscaleSostituto")
            return Regex.Replace(s, @"\s+", "").ToUpperInvariant();

        if (nomeCampo.Contains("Iban", StringComparison.Ordinal))
            return Regex.Replace(s, @"\s+", "").ToUpperInvariant();

        return RimuoviAccenti(Regex.Replace(s, @"\s+", " ").Trim()).ToUpperInvariant();
    }

    private static string RimuoviAccenti(string s)
    {
        var normalizzata = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var c in normalizzata)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                sb.Append(c);
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    private static double Accuratezza(IEnumerable<CampoConfronto> campi)
    {
        var lista = campi.ToList();
        return lista.Count == 0 ? 0 : (double)lista.Count(c => c.Corretto) / lista.Count;
    }

    private static double Copertura(IEnumerable<CampoConfronto> campi)
    {
        var lista = campi.ToList();
        return lista.Count == 0 ? 0 : (double)lista.Count(c => c.Coperto) / lista.Count;
    }

    private static double TassoHil(IEnumerable<CampoConfronto> campi)
    {
        var lista = campi.Where(c => c.Estratto).ToList();
        return lista.Count == 0 ? 0 : (double)lista.Count(c => c.Hil) / lista.Count;
    }

    private static double TassoHallucination(IEnumerable<CampoConfronto> campi)
    {
        var lista = campi.Where(c => c.Atteso is null).ToList();
        return lista.Count == 0 ? 0 : (double)lista.Count(c => c.Hallucination) / lista.Count;
    }

    /// <summary>ECE (10 bin, pesato per dimensione bin) — stessa formula di D1, solo su campi effettivamente estratti (Confidence ha senso solo lì).</summary>
    private static double Ece(IEnumerable<CampoConfronto> campi, int numeroBin = 10)
    {
        var lista = campi.Where(c => c.Estratto).ToList();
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

    private static void ScriviReport(
        string reportsDir, Manifest manifest, List<DocumentoMisurato> misurati, List<DocumentoMisurato> misuratiAB)
    {
        var obbligatori = misurati.SelectMany(m => m.Campi).Where(c => c.Obbligatorio).ToList();
        var tuttiICampi = misurati.SelectMany(m => m.Campi).ToList();

        var perResa = misurati.GroupBy(m => m.Resa).ToDictionary(g => g.Key, g => RiepilogoResa(g.ToList()));
        var perTipo = misurati.GroupBy(m => m.Tipo).ToDictionary(g => g.Key, g => RiepilogoResa(g.ToList()));
        var perResaTipo = misurati.GroupBy(m => (m.Resa, m.Tipo))
            .ToDictionary(g => $"{g.Key.Resa}/{g.Key.Tipo}", g => RiepilogoResa(g.ToList()));

        var rifiutati = misurati.Where(m => m.Rifiutato)
            .Select(m => new RigaRifiutato(m.FascicoloId, m.Tipo, m.Resa, m.RifiutatoDaGate, m.NotaFallimento))
            .ToList();

        var jsonReport = new
        {
            corpus = manifest.Generato,
            documentiTotali = manifest.Fascicoli.Sum(f => f.Documenti.Count),
            fascicoliTotali = manifest.Fascicoli.Count,
            estrazioniTotali = misurati.Count,
            modelloDefault = ModelloDefault,
            accuratezzaGlobaleObbligatori = Accuratezza(obbligatori),
            accuratezzaGlobaleTutti = Accuratezza(tuttiICampi),
            coperturaGlobale = Copertura(tuttiICampi),
            eceGlobale = Ece(tuttiICampi),
            tassoHilCampi = TassoHil(tuttiICampi),
            tassoHilDocumenti = misurati.Count(m => !m.Rifiutato && m.Campi.Any(c => c.Hil)) / (double)Math.Max(1, misurati.Count(m => !m.Rifiutato)),
            tassoHallucination = TassoHallucination(tuttiICampi),
            documentiRifiutati = rifiutati.Count,
            documentiRifiutatiDalGateQualita = rifiutati.Count(r => r.RifiutatoDaGate),
            costoTotaleUsd = misurati.Sum(m => m.CostoUsd),
            latenzaMediaMs = misurati.Count > 0 ? misurati.Average(m => m.LatenzaMs) : 0,
            latenzaMaxMs = misurati.Count > 0 ? misurati.Max(m => m.LatenzaMs) : 0,
            inputTokensTotali = misurati.Sum(m => m.InputTokens),
            outputTokensTotali = misurati.Sum(m => m.OutputTokens),
            perResa,
            perTipoDocumento = perTipo,
            perResaEPerTipo = perResaTipo,
            rifiutati,
            abGpt41 = misuratiAB.Count == 0 ? null : new
            {
                estrazioni = misuratiAB.Count,
                ambito = "BustaPaga/ObisM/CertificatoStipendioQuotaCedibile, resa foto",
                accuratezzaObbligatori = Accuratezza(misuratiAB.SelectMany(m => m.Campi).Where(c => c.Obbligatorio)),
                accuratezzaTutti = Accuratezza(misuratiAB.SelectMany(m => m.Campi)),
                ece = Ece(misuratiAB.SelectMany(m => m.Campi)),
                costoTotaleUsd = misuratiAB.Sum(m => m.CostoUsd),
                latenzaMediaMs = misuratiAB.Count > 0 ? misuratiAB.Average(m => m.LatenzaMs) : 0,
                confrontoConMini = ConfrontoAB(misurati, misuratiAB),
            },
            perDocumento = misurati.Concat(misuratiAB).Select(m => new
            {
                m.FascicoloId,
                m.Platea,
                m.Variante,
                m.Tipo,
                m.Resa,
                m.Modello,
                accuratezza = Accuratezza(m.Campi),
                m.InputTokens,
                m.OutputTokens,
                m.CostoUsd,
                m.LatenzaMs,
                m.Rifiutato,
                m.RifiutatoDaGate,
                m.NotaFallimento,
                campi = m.Campi.Select(c => new { c.Nome, c.Obbligatorio, c.Atteso, c.Effettivo, c.Confidence, c.Corretto, c.Hil }),
            }),
        };

        File.WriteAllText(
            Path.Combine(reportsDir, "estrazione-realistico.json"),
            JsonSerializer.Serialize(jsonReport, new JsonSerializerOptions { WriteIndented = true }));

        ScriviReportMarkdown(reportsDir, manifest, misurati, misuratiAB, obbligatori, tuttiICampi, perResa, perTipo, rifiutati);
    }

    private static object RiepilogoResa(List<DocumentoMisurato> documenti)
    {
        var campi = documenti.SelectMany(d => d.Campi).ToList();
        var obbligatori = campi.Where(c => c.Obbligatorio).ToList();
        return new
        {
            documenti = documenti.Count,
            accuratezzaObbligatori = Accuratezza(obbligatori),
            accuratezzaTutti = Accuratezza(campi),
            copertura = Copertura(campi),
            ece = Ece(campi),
            tassoHil = TassoHil(campi),
            rifiutati = documenti.Count(d => d.Rifiutato),
            costoUsd = documenti.Sum(d => d.CostoUsd),
            latenzaMediaMs = documenti.Count > 0 ? documenti.Average(d => d.LatenzaMs) : 0,
        };
    }

    private static object ConfrontoAB(List<DocumentoMisurato> misurati, List<DocumentoMisurato> misuratiAB)
    {
        var chiaviAB = misuratiAB.Select(m => (m.FascicoloId, m.Tipo)).ToHashSet();
        var miniStessiDocumenti = misurati
            .Where(m => m.Resa == "foto" && m.Modello == ModelloDefault && chiaviAB.Contains((m.FascicoloId, m.Tipo)))
            .SelectMany(m => m.Campi)
            .ToList();
        return new
        {
            miniSuStessiDocumenti = new
            {
                accuratezzaObbligatori = Accuratezza(miniStessiDocumenti.Where(c => c.Obbligatorio)),
                accuratezzaTutti = Accuratezza(miniStessiDocumenti),
            },
        };
    }

    private static void ScriviReportMarkdown(
        string reportsDir, Manifest manifest, List<DocumentoMisurato> misurati, List<DocumentoMisurato> misuratiAB,
        List<CampoConfronto> obbligatori, List<CampoConfronto> tuttiICampi,
        Dictionary<string, object> perResa, Dictionary<string, object> perTipo, List<RigaRifiutato> rifiutati)
    {
        var md = new StringBuilder();
        md.AppendLine($"# Report R6 — misura estrazione su corpus realistico ({manifest.Fascicoli.Sum(f => f.Documenti.Count)} documenti × 3 rese)");
        md.AppendLine();
        md.AppendLine($"Corpus: `data/cqs-demo/corpus/realistico/cqs-corpus/` — {manifest.Fascicoli.Count} fascicoli, " +
                       $"{manifest.Fascicoli.Sum(f => f.Documenti.Count)} documenti, {misurati.Count} estrazioni con `{ModelloDefault}`.");
        md.AppendLine();
        md.AppendLine($"- Accuratezza globale campi **obbligatori**: **{Accuratezza(obbligatori):P1}**");
        md.AppendLine($"- Accuratezza globale tutti i campi: **{Accuratezza(tuttiICampi):P1}**");
        md.AppendLine($"- Copertura (campo non nullo estratto): {Copertura(tuttiICampi):P1}");
        md.AppendLine($"- ECE (calibrazione confidence): **{Ece(tuttiICampi):0.000}**");
        md.AppendLine($"- Tasso HIL sui campi estratti (confidence < {SogliaHil:0.0}): {TassoHil(tuttiICampi):P1}");
        md.AppendLine($"- Documenti rifiutati dal gate qualità: {rifiutati.Count(r => r.RifiutatoDaGate)} / {misurati.Count}");
        md.AppendLine($"- Documenti rifiutati per altra causa: {rifiutati.Count - rifiutati.Count(r => r.RifiutatoDaGate)}");
        md.AppendLine($"- Costo totale ({ModelloDefault}): ${misurati.Sum(m => m.CostoUsd):0.0000}");
        md.AppendLine($"- Latenza media: {(misurati.Count > 0 ? misurati.Average(m => m.LatenzaMs) : 0):0} ms (max {(misurati.Count > 0 ? misurati.Max(m => m.LatenzaMs) : 0)} ms)");
        md.AppendLine();

        md.AppendLine("## Per resa");
        md.AppendLine();
        md.AppendLine("| Resa | Documenti | Acc. obbligatori | Acc. tutti | Copertura | ECE | Tasso HIL | Rifiutati | Costo USD |");
        md.AppendLine("|---|---|---|---|---|---|---|---|---|");
        foreach (var (resa, riepilogoObj) in perResa.OrderBy(kv => kv.Key))
        {
            dynamic r = riepilogoObj;
            md.AppendLine($"| {resa} | {r.documenti} | {r.accuratezzaObbligatori:P1} | {r.accuratezzaTutti:P1} | {r.copertura:P1} | {r.ece:0.000} | {r.tassoHil:P1} | {r.rifiutati} | {r.costoUsd:0.0000} |");
        }
        md.AppendLine();

        md.AppendLine("## Per tipo documento");
        md.AppendLine();
        md.AppendLine("| Tipo | Documenti | Acc. obbligatori | Acc. tutti | Copertura | ECE | Tasso HIL | Rifiutati |");
        md.AppendLine("|---|---|---|---|---|---|---|---|");
        foreach (var (tipo, riepilogoObj) in perTipo.OrderBy(kv => kv.Key))
        {
            dynamic r = riepilogoObj;
            md.AppendLine($"| {tipo} | {r.documenti} | {r.accuratezzaObbligatori:P1} | {r.accuratezzaTutti:P1} | {r.copertura:P1} | {r.ece:0.000} | {r.tassoHil:P1} | {r.rifiutati} |");
        }
        md.AppendLine();

        md.AppendLine("## Documenti rifiutati (gate qualità o altro)");
        md.AppendLine();
        if (rifiutati.Count == 0)
        {
            md.AppendLine("Nessuno.");
        }
        else
        {
            md.AppendLine("| Fascicolo | Tipo | Resa | Gate qualità | Motivo |");
            md.AppendLine("|---|---|---|---|---|");
            foreach (var r in rifiutati)
                md.AppendLine($"| {r.FascicoloId} | {r.Tipo} | {r.Resa} | {(r.RifiutatoDaGate ? "si" : "NO")} | {r.NotaFallimento} |");
        }
        md.AppendLine();

        if (misuratiAB.Count > 0)
        {
            var campiAB = misuratiAB.SelectMany(m => m.Campi).ToList();
            var chiaviAB = misuratiAB.Select(m => (m.FascicoloId, m.Tipo)).ToHashSet();
            var miniStessi = misurati
                .Where(m => m.Resa == "foto" && m.Modello == ModelloDefault && chiaviAB.Contains((m.FascicoloId, m.Tipo)))
                .SelectMany(m => m.Campi).ToList();

            md.AppendLine("## A/B `gpt-4.1` vs `gpt-4.1-mini` — documenti difficili, resa foto");
            md.AppendLine();
            md.AppendLine($"Ambito: `BustaPaga`/`ObisM`/`CertificatoStipendioQuotaCedibile`, {misuratiAB.Count} documenti, resa `.foto.jpg` (la più difficile).");
            md.AppendLine();
            md.AppendLine("| Modello | Acc. obbligatori | Acc. tutti | ECE | Costo USD | Latenza media ms |");
            md.AppendLine("|---|---|---|---|---|---|");
            md.AppendLine($"| {ModelloAvanzato} | {Accuratezza(campiAB.Where(c => c.Obbligatorio)):P1} | {Accuratezza(campiAB):P1} | {Ece(campiAB):0.000} | {misuratiAB.Sum(m => m.CostoUsd):0.0000} | {(misuratiAB.Count > 0 ? misuratiAB.Average(m => m.LatenzaMs) : 0):0} |");
            md.AppendLine($"| {ModelloDefault} (stessi documenti) | {Accuratezza(miniStessi.Where(c => c.Obbligatorio)):P1} | {Accuratezza(miniStessi):P1} | {Ece(miniStessi):0.000} | n/d | n/d |");
            md.AppendLine();
        }

        File.WriteAllText(Path.Combine(reportsDir, "estrazione-realistico.md"), md.ToString());
    }

    private static Manifest LeggiManifest(string corpusRoot)
    {
        var json = File.ReadAllText(Path.Combine(corpusRoot, "manifest.json"));
        return JsonSerializer.Deserialize<Manifest>(json) ?? throw new InvalidOperationException("manifest.json vuoto o non deserializzabile.");
    }

    private static JsonDocument LeggiGroundTruth(string path) => JsonDocument.Parse(File.ReadAllText(path));

    private static string TrovaRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "GECO.Omni.Cqs.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? Directory.GetCurrentDirectory();
    }
}
