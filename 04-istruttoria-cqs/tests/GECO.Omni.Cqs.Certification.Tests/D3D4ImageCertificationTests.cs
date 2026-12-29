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
/// R4 a scala:
/// misura <see cref="VisionDocumentExtractor"/> reale sui gradini D3 (scansioni pulite, 1 severità)
/// e D4 (foto: prospettiva/sfocatura/ombre/JPEG, 3 severità) generati da
/// <c>tools/GECO.Omni.CqsImageCorpusGenerator</c> — 24 immagini su 4 tipi documento (busta paga
/// privata in 3 layout, certificato di stipendio, OBIS/M, Certificazione Unica). A differenza dello
/// spike (<c>Category=Spike</c>, segnale non certificazione), questo è <c>Category=Certification</c>:
/// stesso trattamento di D1, corpus versionato con ground truth, report per gradino.
///
/// Misura per ogni gradino (e per severità dentro D4): accuratezza globale, accuratezza campi
/// critici, ECE, e — come nello spike — quanti errori sui campi critici vengono **intercettati**
/// dalla confidence composita (checksum di formato + accordo cross-documento non applicabile qui,
/// un solo documento per pratica sintetica) invece di passare silenziosamente. Nessun gate sulle
/// soglie di valore (§5.3 B) — solo misura e report, da calibrare sui numeri veri.
/// </summary>
[Trait("Category", "Certification")]
public class D3D4ImageCertificationTests
{
    private const string OpenAiProviderKey = "openai";
    private const string Modello = "gpt-4.1-mini";
    private const string MarcatoreDaVerificare = "Da verificare";

    /// <summary>Stesso elenco di R2/spike (§5.2/§5.3) — duplicato apposta, stesso principio di <see cref="Normalizza"/> sotto.</summary>
    private static readonly HashSet<string> CampiCritici =
        new(StringComparer.Ordinal) { "CodiceFiscale", "NettoMensile", "QuotaCedibile", "QuotaCedibileAttestata", "CessioniODelegheInCorso" };

    private static readonly string CorpusRoot = Path.Combine(TrovaRepoRoot(), "data", "cqs-demo", "corpus");

    private sealed record ManifestVoce(
        string Id, string TipoDocumento, string Severita, double SkewGradi, double SkewXAffine, double BlurSigma,
        double OmbraIntensita, double RumoreIntensita, int JpegQuality, string SorgentePdf, string GroundTruthPath, string Immagine);
    private sealed record Manifest(string Descrizione, IReadOnlyList<ManifestVoce> Varianti);
    private sealed record GroundTruth(
        string TipoDocumento, string Variante, string NomeFile, string Layout, string Persona,
        IReadOnlyDictionary<string, string?> CampiAttesi);

    private sealed record CampoConfronto(string Nome, bool Critico, string? Atteso, string? Effettivo, double Confidence, bool Corretto, bool Intercettato);

    private sealed record RigaRisultato(
        string Gradino, string Id, string TipoDocumento, string Severita, double Accuratezza,
        long LatenzaMs, string? NotaErrore, IReadOnlyList<CampoConfronto> Campi, IReadOnlyList<CampoEstratto> CampiGrezzi);

    /// <summary>Campi condivisi tra lo schema di <see cref="TipoDocumento.BustaPaga"/> e <see cref="TipoDocumento.CertificatoStipendioQuotaCedibile"/> — stessa persona, stessi valori attesi per costruzione (vedi il generatore).</summary>
    private static readonly string[] CampiCondivisiBustaCertificato = ["NettoMensile", "CessioniODelegheInCorso", "TfrMaturato"];

    [Fact]
    public async Task Misura_accuratezza_e_soglia_A_sui_gradini_D3_D4()
    {
        var apiKey = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
        if (string.IsNullOrWhiteSpace(apiKey))
            return; // Nessuna credenziale live disponibile: no-op, come gli altri harness on-demand.

        var services = new ServiceCollection();
        services.AddOpenAiProvider(opts => opts.ApiKey = apiKey, providerKey: OpenAiProviderKey);
        await using var provider = services.BuildServiceProvider();
        var aiClient = provider.GetRequiredKeyedService<IAiResponsesClient>(OpenAiProviderKey);
        var extractor = new VisionDocumentExtractor(aiClient, new ExtractionOptions { Model = Modello });

        var risultatiD3 = await EseguiGradino("D3", extractor);
        var risultatiD4 = await EseguiGradino("D4", extractor);

        ScriviReportGradino("D3", risultatiD3, SimulaCrossDocumento(risultatiD3));
        ScriviReportGradino("D4", risultatiD4, SimulaCrossDocumento(risultatiD4), raggruppaPerSeverita: true);

        // Nessun gate sull'accuratezza o sull'intercettazione: misura e report (vedi commento XML
        // della classe) — le soglie di valore si calibrano sui numeri, non si assumono in anticipo.
        Assert.NotEmpty(risultatiD3);
        Assert.NotEmpty(risultatiD4);
    }

    private static async Task<List<RigaRisultato>> EseguiGradino(string gradino, VisionDocumentExtractor extractor)
    {
        var gradinoRoot = Path.Combine(CorpusRoot, gradino);
        var manifest = LeggiManifest(gradinoRoot);
        var risultati = new List<RigaRisultato>();

        foreach (var voce in manifest.Varianti)
        {
            var tipo = Enum.Parse<TipoDocumento>(voce.TipoDocumento);
            var groundTruth = LeggiGroundTruth(gradinoRoot, voce);

            IReadOnlyList<CampoEstratto> campi = [];
            string? notaErrore = null;
            var cronometro = Stopwatch.StartNew();
            try
            {
                await using var stream = File.OpenRead(Path.Combine(gradinoRoot, voce.Immagine));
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
            risultati.Add(new RigaRisultato(gradino, voce.Id, voce.TipoDocumento, voce.Severita, accuratezza, cronometro.ElapsedMilliseconds, notaErrore, confronti, campi));
        }

        return risultati;
    }

    /// <summary>
    /// Il resto di questo harness estrae ogni immagine come un documento isolato (nessuna pratica
    /// multi-documento assemblata) — quindi <see cref="CrossDocumentReconciler"/>, il terzo segnale
    /// della confidence composita (R3 §4.3 punto 3, cablato in <c>EstraiDocumentoTool</c>), non è mai
    /// esercitato dalla misura sopra: quel "tasso di intercettazione" riflette **solo**
    /// <c>FieldFormatValidator</c> (checksum/plausibilità di formato), non l'intera rete di sicurezza.
    /// Per non lasciare la domanda "e il cross-documento?" senza risposta, questa simulazione
    /// riusa i campi già estratti (nessuna chiamata aggiuntiva al modello) e applica il
    /// <see cref="CrossDocumentReconciler"/> **reale** a coppie busta-paga/certificato-di-stipendio
    /// della stessa severità — stessa persona, stessi valori attesi per costruzione (il generatore
    /// li rende coerenti apposta) — sui campi che i due schemi condividono
    /// (<see cref="CampiCondivisiBustaCertificato"/>).
    /// </summary>
    private static List<object> SimulaCrossDocumento(List<RigaRisultato> righe)
    {
        var risultati = new List<object>();

        foreach (var severita in righe.Select(r => r.Severita).Distinct())
        {
            var busta = righe.FirstOrDefault(r => r.Id.StartsWith("busta-paga-privata-letter-", StringComparison.Ordinal) && r.Severita == severita);
            var certificato = righe.FirstOrDefault(r => r.Id.StartsWith("certificato-stipendio-privato-", StringComparison.Ordinal) && r.Severita == severita);
            if (busta is null || certificato is null) continue;

            var docBusta = new DocumentoPratica(busta.Id, TipoDocumento.BustaPaga, busta.Id, "jpg", busta.CampiGrezzi);
            var docCertificato = new DocumentoPratica(certificato.Id, TipoDocumento.CertificatoStipendioQuotaCedibile, certificato.Id, "jpg", certificato.CampiGrezzi);

            foreach (var nomeCampo in CampiCondivisiBustaCertificato)
            {
                foreach (var incongruenza in CrossDocumentReconciler.ConfrontaStrutturato([docBusta, docCertificato], nomeCampo))
                {
                    risultati.Add(new
                    {
                        severita,
                        campo = nomeCampo,
                        documento1 = incongruenza.DocumentoIdRiferimento,
                        valore1 = incongruenza.CampoRiferimento.Valore,
                        documento2 = incongruenza.DocumentoIdConfronto,
                        valore2 = incongruenza.CampoConfronto.Valore,
                        scostamentoRelativo = incongruenza.ScostamentoRelativo,
                    });
                }
            }
        }

        return risultati;
    }

    /// <summary>Stesso match normalizzato di R2/spike (§5.2) — duplicato apposta.</summary>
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

    /// <summary>Stessa formula di R2/spike (10 bin, pesata per dimensione bin) — duplicata apposta.</summary>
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

    private static object RiepilogoMetriche(IEnumerable<CampoConfronto> campi)
    {
        var lista = campi.ToList();
        var critici = lista.Where(c => c.Critico).ToList();
        var criticiErrati = critici.Where(c => !c.Corretto).ToList();
        var criticiErratiIntercettati = criticiErrati.Where(c => c.Intercettato).ToList();

        return new
        {
            campiTotali = lista.Count,
            accuratezzaGlobale = lista.Count == 0 ? 0 : (double)lista.Count(c => c.Corretto) / lista.Count,
            accuratezzaCampiCritici = critici.Count == 0 ? (double?)null : (double)critici.Count(c => c.Corretto) / critici.Count,
            ece = Ece(lista),
            criticiErratiTotali = criticiErrati.Count,
            criticiErratiIntercettati = criticiErratiIntercettati.Count,
            tassoIntercettazioneCriticiErrati = criticiErrati.Count == 0 ? (double?)null : (double)criticiErratiIntercettati.Count / criticiErrati.Count,
            totaleHilScattati = lista.Count(c => c.Intercettato),
        };
    }

    private static void ScriviReportGradino(string gradino, List<RigaRisultato> righe, List<object> incongruenzeCrossDocumento, bool raggruppaPerSeverita = false)
    {
        var reportsDir = Path.Combine(CorpusRoot, gradino, "reports");
        Directory.CreateDirectory(reportsDir);

        var tuttiICampi = righe.SelectMany(r => r.Campi).ToList();

        var md = new StringBuilder();
        md.AppendLine($"# Certificazione immagini — gradino {gradino}");
        md.AppendLine();
        md.AppendLine($"Modello: `{Modello}`, via `VisionDocumentExtractor` di produzione. Documenti: {righe.Count}.");
        md.AppendLine("Nessun gate sulle soglie di valore (§5.3 B) — solo misura e report.");
        md.AppendLine();

        void ScriviBlocco(string titolo, IEnumerable<RigaRisultato> sottoinsieme)
        {
            var lista = sottoinsieme.ToList();
            var campi = lista.SelectMany(r => r.Campi).ToList();
            var critici = campi.Where(c => c.Critico).ToList();
            var criticiErrati = critici.Where(c => !c.Corretto).ToList();
            var criticiErratiIntercettati = criticiErrati.Where(c => c.Intercettato).ToList();
            var accuratezzaGlobale = campi.Count == 0 ? 0 : (double)campi.Count(c => c.Corretto) / campi.Count;
            var accuratezzaCritici = critici.Count == 0 ? (double?)null : (double)critici.Count(c => c.Corretto) / critici.Count;
            var ece = Ece(campi);
            var totaleHil = campi.Count(c => c.Intercettato);

            md.AppendLine($"## {titolo}");
            md.AppendLine();
            md.AppendLine($"- Documenti: {lista.Count}, campi totali: {campi.Count}");
            md.AppendLine($"- Accuratezza globale: **{accuratezzaGlobale:P1}**");
            md.AppendLine($"- Accuratezza campi critici: {(accuratezzaCritici is null ? "n/d" : $"**{accuratezzaCritici:P1}**")}");
            md.AppendLine($"- ECE (target §5.3 B ≤ 0.10): **{ece:0.000}**");
            md.AppendLine($"- Campi critici sbagliati: {criticiErrati.Count}");
            md.AppendLine(
                criticiErrati.Count == 0
                    ? "- Tasso di intercettazione critici errati: n/d (nessun campo critico sbagliato)"
                    : $"- Tasso di intercettazione critici errati (obiettivo §5.3 A: ~100%): **{(double)criticiErratiIntercettati.Count / criticiErrati.Count:P1}** ({criticiErratiIntercettati.Count}/{criticiErrati.Count})");
            md.AppendLine($"- Campi totali marcati «Da verificare» (HIL): {totaleHil} su {campi.Count} — tenere d'occhio l'over-blocking.");
            if (criticiErrati.Except(criticiErratiIntercettati).Any())
            {
                md.AppendLine();
                md.AppendLine("  **Critici sbagliati E non intercettati:**");
                foreach (var c in criticiErrati.Except(criticiErratiIntercettati))
                    md.AppendLine($"  - `{c.Nome}`: atteso `{c.Atteso}`, ottenuto `{c.Effettivo}`, confidence {c.Confidence:0.00}");
            }
            md.AppendLine();
        }

        ScriviBlocco($"Complessivo — {gradino}", righe);

        if (raggruppaPerSeverita)
        {
            foreach (var gruppo in righe.GroupBy(r => r.Severita).OrderBy(g => g.Key))
                ScriviBlocco($"Severità: {gruppo.Key}", gruppo);
        }

        md.AppendLine("## Simulazione accordo cross-documento (busta paga vs certificato di stipendio)");
        md.AppendLine();
        md.AppendLine("Il resto di questo report misura **solo** `FieldFormatValidator` (checksum/plausibilità");
        md.AppendLine("di formato): ogni immagine è estratta come documento isolato, nessuna pratica");
        md.AppendLine("multi-documento assemblata, quindi `CrossDocumentReconciler` (il terzo segnale della");
        md.AppendLine("confidence composita, R3 §4.3 punto 3) non viene mai esercitato sopra. Questa sezione");
        md.AppendLine("colma il buco riusando i campi già estratti (nessuna chiamata aggiuntiva al modello):");
        md.AppendLine("applica il `CrossDocumentReconciler` **reale** a coppie busta-paga-privata-letter /");
        md.AppendLine("certificato-stipendio-privato della stessa severità (stessa persona, stessi valori");
        md.AppendLine("attesi per costruzione) sui campi condivisi (`NettoMensile`, `CessioniODelegheInCorso`,");
        md.AppendLine("`TfrMaturato`).");
        md.AppendLine();
        if (incongruenzeCrossDocumento.Count == 0)
        {
            md.AppendLine("Nessuna incongruenza cross-documento rilevata su questo gradino (le due estrazioni concordano su tutti i campi condivisi, per ogni severità disponibile).");
        }
        else
        {
            md.AppendLine("| Severità | Campo | Documento 1 | Valore 1 | Documento 2 | Valore 2 | Scostamento |");
            md.AppendLine("|---|---|---|---|---|---|---|");
            foreach (dynamic inc in incongruenzeCrossDocumento)
                md.AppendLine($"| {inc.severita} | {inc.campo} | {inc.documento1} | {inc.valore1} | {inc.documento2} | {inc.valore2} | {inc.scostamentoRelativo:P1} |");
            md.AppendLine();
            md.AppendLine($"**{incongruenzeCrossDocumento.Count} incongruenza/e cross-documento rilevata/e** — in una pratica reale (via `EstraiDocumentoTool`) entrambi i campi coinvolti verrebbero marcati \"Da verificare\" e la sospensione richiesta, indipendentemente da quanto l'estrattore si dichiari sicuro (verificato deterministicamente in `EstraiDocumentoToolTests`).");
        }
        md.AppendLine();
        md.AppendLine("## Dettaglio per documento");
        md.AppendLine();
        md.AppendLine("| Variante | Tipo | Severità | Accuratezza | Latenza ms | Nota |");
        md.AppendLine("|---|---|---|---|---|---|");
        foreach (var r in righe)
            md.AppendLine($"| {r.Id} | {r.TipoDocumento} | {r.Severita} | {r.Accuratezza:P0} | {r.LatenzaMs} | {r.NotaErrore ?? ""} |");

        File.WriteAllText(Path.Combine(reportsDir, $"certification-report-{gradino.ToLowerInvariant()}.md"), md.ToString());

        var jsonReport = new
        {
            gradino,
            modello = Modello,
            complessivo = RiepilogoMetriche(tuttiICampi),
            incongruenzeCrossDocumento = incongruenzeCrossDocumento,
            perSeverita = raggruppaPerSeverita
                ? righe.GroupBy(r => r.Severita).ToDictionary(g => g.Key, g => RiepilogoMetriche(g.SelectMany(r => r.Campi)))
                : null,
            righe = righe.Select(r => new
            {
                r.Id,
                r.TipoDocumento,
                r.Severita,
                r.Accuratezza,
                r.LatenzaMs,
                r.NotaErrore,
                campi = r.Campi.Select(c => new { c.Nome, c.Critico, c.Atteso, c.Effettivo, c.Confidence, c.Corretto, c.Intercettato }),
            }),
        };
        File.WriteAllText(
            Path.Combine(reportsDir, $"certification-report-{gradino.ToLowerInvariant()}.json"),
            JsonSerializer.Serialize(jsonReport, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static Manifest LeggiManifest(string gradinoRoot)
    {
        var json = File.ReadAllText(Path.Combine(gradinoRoot, "manifest.json"));
        return JsonSerializer.Deserialize<Manifest>(json) ?? throw new InvalidOperationException("manifest.json vuoto o non deserializzabile.");
    }

    private static GroundTruth LeggiGroundTruth(string gradinoRoot, ManifestVoce voce)
    {
        var json = File.ReadAllText(Path.Combine(gradinoRoot, voce.GroundTruthPath));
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
