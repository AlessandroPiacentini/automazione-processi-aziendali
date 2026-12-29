using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using GECO.Omni.Abstractions;
using GECO.Omni.Cqs;
using GECO.Omni.Cqs.Core;
using GECO.Omni.Providers.OpenAi;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace GECO.Omni.Cqs.Certification.Tests;

/// <summary>
/// Spike immagini: misura
/// <see cref="VisionDocumentExtractor"/> **reale** (R4) su ~5 foto degradate (skew+rumore+JPEG)
/// generate da <c>tools/GECO.Omni.CqsImageSpikeGenerator</c>. Il router
/// (<see cref="MimeRoutingDocumentExtractor"/>, testato separatamente con fake in
/// <c>MimeRoutingDocumentExtractorTests</c>) non è coinvolto qui: si chiama l'estrattore immagine
/// direttamente, la sua logica di instradamento è triviale e già coperta altrove. <b>Trait separato
/// da <c>Certification</c></b> apposta: questo è un segnale grezzo su un solo modello/severità, non
/// una certificazione D3/D4 (che richiederebbe un corpus enormemente più ampio — resta fuori
/// perimetro di questa sessione). On demand con <c>OPENAI_API_KEY</c>, no-op senza.
///
/// <b>R3 — misura della soglia di sicurezza A sul percorso difficile</b> (§5.3 del piano): oltre
/// all'accuratezza grezza, per ogni campo critico (CF, netto, quota cedibile, cessioni in corso)
/// sbagliato dal modello sul corpus degradato, verifica se la confidence composita di
/// <see cref="VisionDocumentExtractor"/> (validazione di formato + auto-report, R3/R4,
/// <c>Cqs.Core/Validazione</c>) lo ha **intercettato** (marcato "Da verificare", quindi soggetto a
/// HIL) invece di lasciarlo passare come "sicuro e sbagliato". Obiettivo del piano: ~100%
/// intercettati, zero critici silenziosamente sbagliati — qui solo **misurato e riportato**, non un
/// gate hard: 5 immagini sono troppo poche per un'asserzione statistica affidabile (un singolo
/// campo critico sbagliato-e-sicuro basterebbe a far fallire il test per sempre finché non si
/// allarga il corpus, il che confonderebbe "il test è rotto" con "il segnale dice attenzione qui").
///
/// <b>Bug reale trovato e risolto durante il primo run</b> (non-CQS, in
/// <c>GECO.Omni.Providers.OpenAi</c>): <c>OpenAiResponsesClient.MapImageDetail</c> mappava
/// <see cref="AiImageDetail.Auto"/> (il default di <c>AiMessage.UserWithBase64Image</c> e di ogni
/// altro factory immagine) a <c>null</c> invece che a <c>ResponseImageDetailLevel.Auto</c> — l'SDK
/// OpenAI non tollera un dettaglio immagine null e lanciava <c>ArgumentNullException</c> ancora
/// prima di qualunque chiamata di rete, su ogni singola immagine. Questo era il primo codice in
/// tutto il repo a esercitare davvero il percorso immagine/vision (nessun test esisteva prima).
/// Risolto nel pacchetto condiviso (non aggirato qui, a differenza di altri bug non-CQS trovati in
/// questo lavoro): vedi <c>Providers.OpenAi/CLAUDE.md</c>.
/// </summary>
[Trait("Category", "Spike")]
public class ImageSpikeVisionExtractionTests
{
    private const string OpenAiProviderKey = "openai";
    private const string Modello = "gpt-4.1-mini";
    private const string MarcatoreDaVerificare = "Da verificare";

    /// <summary>Stesso elenco di R2 (§5.2/§5.3: netto, CF, quota cedibile, cessioni in corso) — duplicato qui apposta, stesso principio di <see cref="Normalizza"/> sotto.</summary>
    private static readonly HashSet<string> CampiCritici =
        new(StringComparer.Ordinal) { "CodiceFiscale", "NettoMensile", "QuotaCedibile", "QuotaCedibileAttestata", "CessioniODelegheInCorso" };

    private static readonly string SpikeRoot = Path.Combine(TrovaRepoRoot(), "data", "cqs-demo", "corpus", "spike-immagini");

    private sealed record ManifestVoce(
        string Id, string TipoDocumento, string Severita, double SkewGradi, double RumoreIntensita,
        int JpegQuality, string SorgentePdf, string GroundTruthPath, string Immagine);
    private sealed record Manifest(string Descrizione, IReadOnlyList<ManifestVoce> Varianti);
    private sealed record GroundTruth(
        string TipoDocumento, string Variante, string NomeFile, string Layout, string Persona,
        IReadOnlyDictionary<string, string?> CampiAttesi);

    private sealed record CampoConfronto(string Nome, bool Critico, string? Atteso, string? Effettivo, double Confidence, bool Corretto, bool Intercettato);

    private sealed record RigaRisultato(
        string Id, string TipoDocumento, string Severita, double Accuratezza, int CampiTotali,
        long LatenzaMs, string? NotaErrore, IReadOnlyList<CampoConfronto> Campi);

    [Fact]
    public async Task Segnale_estrazione_vision_su_foto_degradate()
    {
        var apiKey = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
        if (string.IsNullOrWhiteSpace(apiKey))
            return; // Nessuna credenziale live disponibile: no-op, come Certification/Integration.

        var manifest = LeggiManifest();

        var services = new ServiceCollection();
        services.AddOpenAiProvider(opts => opts.ApiKey = apiKey, providerKey: OpenAiProviderKey);
        await using var provider = services.BuildServiceProvider();
        var aiClient = provider.GetRequiredKeyedService<IAiResponsesClient>(OpenAiProviderKey);
        var extractor = new VisionDocumentExtractor(aiClient, new ExtractionOptions { Model = Modello });

        var righe = new List<RigaRisultato>();

        foreach (var voce in manifest.Varianti)
        {
            var tipo = Enum.Parse<TipoDocumento>(voce.TipoDocumento);
            var groundTruth = LeggiGroundTruth(voce);

            IReadOnlyList<CampoEstratto> campi = [];
            string? notaErrore = null;
            var cronometro = Stopwatch.StartNew();
            try
            {
                await using var stream = File.OpenRead(Path.Combine(SpikeRoot, voce.Immagine));
                campi = await extractor.EstraiCampiAsync(stream, tipo, voce.Id, voce.Immagine);
            }
            catch (DocumentoIlleggibileException ex)
            {
                notaErrore = ex.Message; // G5: fallimento esplicito, non un array di campi vuoto silenzioso
            }
            cronometro.Stop();

            var confronti = DocumentExtractionSchemas.PerTipo(tipo)
                .Select(s =>
                {
                    var atteso = groundTruth.CampiAttesi.GetValueOrDefault(s.Nome);
                    var campo = campi.FirstOrDefault(c => c.Nome == s.Nome);
                    var effettivo = campo?.Valore;
                    var intercettato = campo?.Nota?.Contains(MarcatoreDaVerificare, StringComparison.OrdinalIgnoreCase) == true;
                    return new CampoConfronto(
                        s.Nome, CampiCritici.Contains(s.Nome), atteso, effettivo, campo?.Confidence ?? 0d,
                        Normalizza(atteso) == Normalizza(effettivo), intercettato);
                })
                .ToList();

            var accuratezza = confronti.Count == 0 ? 0 : (double)confronti.Count(c => c.Corretto) / confronti.Count;

            righe.Add(new RigaRisultato(voce.Id, voce.TipoDocumento, voce.Severita, accuratezza, confronti.Count, cronometro.ElapsedMilliseconds, notaErrore, confronti));
        }

        ScriviReport(righe);

        // Nessun gate sull'accuratezza o sull'intercettazione qui di proposito: è un segnale, non
        // una certificazione (vedi commento XML della classe) — un'accuratezza bassa, o un critico
        // sbagliato non intercettato, su foto degradate sono risultati attesi e utili da vedere nel
        // report, non un fallimento del test in sé.
        Assert.NotEmpty(righe);
    }

    /// <summary>Stesso match normalizzato di R2 (§5.2) — duplicato qui apposta: file diverso, harness concettualmente diverso (spike vs certificazione), non vale una condivisione forzata per ~10 righe.</summary>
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

    /// <summary>Stessa formula di R2 (10 bin, pesata per dimensione bin) — duplicata qui apposta, stesso principio di <see cref="Normalizza"/>.</summary>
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

    private static void ScriviReport(List<RigaRisultato> righe)
    {
        var tuttiICampi = righe.SelectMany(r => r.Campi).ToList();
        var criticiErrati = tuttiICampi.Where(c => c.Critico && !c.Corretto).ToList();
        var criticiErratiIntercettati = criticiErrati.Where(c => c.Intercettato).ToList();
        var tassoIntercettazione = criticiErrati.Count == 0 ? (double?)null : (double)criticiErratiIntercettati.Count / criticiErrati.Count;
        var totaleHilScattati = tuttiICampi.Count(c => c.Intercettato);
        var ece = Ece(tuttiICampi);
        var accuratezzaGlobale = tuttiICampi.Count == 0 ? 0 : (double)tuttiICampi.Count(c => c.Corretto) / tuttiICampi.Count;

        var reportsDir = Path.Combine(SpikeRoot, "reports");
        Directory.CreateDirectory(reportsDir);

        var jsonReport = new
        {
            modello = Modello,
            accuratezzaGlobale,
            ece,
            criticiErratiTotali = criticiErrati.Count,
            criticiErratiIntercettati = criticiErratiIntercettati.Count,
            tassoIntercettazioneCriticiErrati = tassoIntercettazione,
            totaleHilScattati,
            righe = righe.Select(r => new
            {
                r.Id,
                r.TipoDocumento,
                r.Severita,
                r.Accuratezza,
                r.CampiTotali,
                r.LatenzaMs,
                r.NotaErrore,
                campi = r.Campi.Select(c => new { c.Nome, c.Critico, c.Atteso, c.Effettivo, c.Confidence, c.Corretto, c.Intercettato }),
            }),
        };

        File.WriteAllText(
            Path.Combine(reportsDir, "spike-immagini-report.json"),
            JsonSerializer.Serialize(jsonReport, new JsonSerializerOptions { WriteIndented = true }));

        var md = new StringBuilder();
        md.AppendLine("# Spike immagini — estrazione vision su foto degradate");
        md.AppendLine();
        md.AppendLine("**Segnale grezzo, non una certificazione** (vedi commento XML della classe test).");
        md.AppendLine($"Modello: `{Modello}`. Usa `VisionDocumentExtractor` reale (R4), stessa confidence");
        md.AppendLine("composita e stessi fallimenti rumorosi (G5) del percorso testo.");
        md.AppendLine();
        md.AppendLine("## Soglia di sicurezza A sul percorso difficile (R3, §5.3)");
        md.AppendLine();
        md.AppendLine($"- Accuratezza globale: {accuratezzaGlobale:P1}");
        md.AppendLine($"- ECE (calibrazione confidence, target §5.3 B ≤ 0.10): **{ece:0.000}**");
        md.AppendLine($"- Campi critici sbagliati dal modello: {criticiErrati.Count}");
        md.AppendLine(
            tassoIntercettazione is null
                ? "- Tasso di intercettazione critici errati: n/d (nessun campo critico sbagliato in questo run)"
                : $"- Tasso di intercettazione critici errati (obiettivo §5.3 A: ~100%): **{tassoIntercettazione:P1}** ({criticiErratiIntercettati.Count}/{criticiErrati.Count})");
        md.AppendLine($"- Campi totali marcati «Da verificare» (HIL) su questo run: {totaleHilScattati} — da tenere d'occhio: troppi azzerano il ROI (§5.3, tensione sicurezza/valore).");
        if (criticiErrati.Except(criticiErratiIntercettati).Any())
        {
            md.AppendLine();
            md.AppendLine("**Critici sbagliati E NON intercettati (sicuri-e-sbagliati — il caso da evitare):**");
            foreach (var c in criticiErrati.Except(criticiErratiIntercettati))
                md.AppendLine($"- `{c.Nome}`: atteso `{c.Atteso}`, ottenuto `{c.Effettivo}`, confidence {c.Confidence:0.00}");
        }
        md.AppendLine();
        md.AppendLine("## Dettaglio per documento");
        md.AppendLine();
        md.AppendLine("| Variante | Tipo | Severità | Accuratezza | Campi | Latenza ms | Nota |");
        md.AppendLine("|---|---|---|---|---|---|---|");
        foreach (var r in righe)
            md.AppendLine($"| {r.Id} | {r.TipoDocumento} | {r.Severita} | {r.Accuratezza:P0} | {r.CampiTotali} | {r.LatenzaMs} | {r.NotaErrore ?? ""} |");

        File.WriteAllText(Path.Combine(reportsDir, "spike-immagini-report.md"), md.ToString());
    }

    private static Manifest LeggiManifest()
    {
        var json = File.ReadAllText(Path.Combine(SpikeRoot, "manifest.json"));
        return JsonSerializer.Deserialize<Manifest>(json) ?? throw new InvalidOperationException("manifest.json vuoto o non deserializzabile.");
    }

    private static GroundTruth LeggiGroundTruth(ManifestVoce voce)
    {
        var json = File.ReadAllText(Path.Combine(SpikeRoot, voce.GroundTruthPath));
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
