using System.Text.Json;
using GECO.Omni.Abstractions;
using GECO.Omni.Cqs;
using GECO.Omni.Cqs.Core;
using GECO.Omni.Cqs.Core.Validazione;
using GECO.Omni.Cqs.Tools;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace GECO.Omni.Cqs.Certification.Tests;

/// <summary>
/// R4 punto 3 (§4.4): dopo il gate di qualità immagine (Cqs.Core, <c>QualitaImmagine</c>) e il flag
/// fonte-unica (Cqs.Tools, <c>EstraiDocumentoTool</c>), quanti errori critici del corpus D4 restano
/// "silenziosamente sbagliati" — cioè né rifiutati dal gate, né intercettati da formato/cross-documento/
/// fonte-unica? Rigioca (nessuna chiamata LLM: <c>data/cqs-demo/corpus/D4/reports/certification-report-d4.json</c>
/// è già il risultato di un run reale, committato) ogni campo attraverso la pipeline di produzione
/// reale (<see cref="QualitaImmagine"/> + <see cref="EstraiDocumentoTool"/> con un
/// <see cref="IPraticaStore"/> reale), non una reimplementazione ad-hoc della logica.
///
/// Raggruppamento in pratiche: <c>busta-paga-privata-letter</c> + <c>certificato-stipendio-privato</c>
/// della stessa severità (stessa persona, campi condivisi per costruzione — stesso accoppiamento di
/// <c>D3D4ImageCertificationTests.SimulaCrossDocumento</c>), gli altri quattro tipi
/// (<c>busta-paga-privata-compact/table</c>, <c>obis-m-01</c>, <c>certificazione-unica-01</c>) come
/// pratiche a documento singolo — nessun altro documento del corpus condivide i loro campi critici.
/// </summary>
[Trait("Category", "Certification")]
public class D4ResidualSilentErrorsTests
{
    private static readonly string D4Root = Path.Combine(TrovaRepoRoot(), "data", "cqs-demo", "corpus", "D4");
    private static readonly QualitaImmagineOptions SoglieGate = new();

    private sealed record CampoConfronto(string Nome, bool Critico, string? Atteso, string? Effettivo, double Confidence, bool Corretto, bool Intercettato);
    private sealed record RigaReport(string Id, string TipoDocumento, string Severita, double Accuratezza, IReadOnlyList<CampoConfronto> Campi);
    private sealed record ManifestVoce(string Id, string TipoDocumento, string Severita, string Immagine);
    private sealed record Manifest(string Descrizione, IReadOnlyList<ManifestVoce> Varianti);
    private sealed record ReportD4(string Gradino, string Modello, object Complessivo, object IncongruenzeCrossDocumento, object PerSeverita, IReadOnlyList<RigaReport> Righe);

    private sealed class ContestoFisso(string tenantId) : IAgenticContextProvider
    {
        public Task<AgenticUserContext?> GetUserContextAsync() =>
            Task.FromResult<AgenticUserContext?>(new AgenticUserContext { TenantId = tenantId });
    }

    /// <summary>Restituisce campi pre-registrati (dal report reale) per documento — nessuna chiamata al modello.</summary>
    private sealed class ExtractorARiproduzione(Dictionary<string, IReadOnlyList<CampoEstratto>> campiPerDocumento) : IDocumentExtractor
    {
        public Task<IReadOnlyList<CampoEstratto>> EstraiCampiAsync(
            Stream contenuto, TipoDocumento tipo, string documentoFonteId, string? nomeFile = null, CancellationToken ct = default) =>
            Task.FromResult(campiPerDocumento[documentoFonteId]);
    }

    [Fact]
    public async Task Gate_piu_flag_fonte_unica_azzerano_quasi_tutti_gli_errori_critici_silenziosi_di_D4()
    {
        var report = LeggiReport();
        var manifest = LeggiManifest();
        var immaginePerId = manifest.Varianti.ToDictionary(v => v.Id, v => v.Immagine);

        const string TenantId = "tenant-residuo-d4";

        var gruppi = new (string PraticaId, string[] DocumentoIds)[]
        {
            ("pratica-letter", ["busta-paga-privata-letter-d4-leggera", "certificato-stipendio-privato-d4-leggera"]),
            ("pratica-letter-media", ["busta-paga-privata-letter-d4-media", "certificato-stipendio-privato-d4-media"]),
            ("pratica-letter-forte", ["busta-paga-privata-letter-d4-forte", "certificato-stipendio-privato-d4-forte"]),
        };
        var documentiSingoli = report.Righe
            .Select(r => r.Id)
            .Where(id => !gruppi.SelectMany(g => g.DocumentoIds).Contains(id))
            .Select(id => (PraticaId: $"pratica-{id}", DocumentoIds: new[] { id }));

        var righeDettaglio = new List<string>();
        var rifiutateDalGate = new List<(string Id, int CriticiEvitati)>();
        var residuiSilenziosi = new List<(string PraticaId, string DocumentoId, string Campo, string Atteso, string Effettivo)>();
        var interceptatiOraDaGateOFlag = 0;

        foreach (var (praticaId, documentoIds) in gruppi.Select(g => (g.PraticaId, g.DocumentoIds)).Concat(documentiSingoli))
        {
            var righe = documentoIds.Select(id => report.Righe.Single(r => r.Id == id)).ToList();

            // R4 punto 2: gate di qualità PRIMA di ogni estrazione — un'immagine rifiutata non entra
            // mai nella pratica, i suoi errori critici (se ce ne sono) non vengono estratti affatto.
            var esitiGate = righe.ToDictionary(r => r.Id, r => QualitaImmagine.Valuta(
                File.ReadAllBytes(Path.Combine(D4Root, immaginePerId[r.Id])), SoglieGate));

            foreach (var riga in righe.Where(r => !esitiGate[r.Id].Sufficiente))
            {
                var criticiErratiEvitati = riga.Campi.Count(c => c.Critico && !c.Corretto);
                if (criticiErratiEvitati > 0)
                    rifiutateDalGate.Add((riga.Id, criticiErratiEvitati));
                righeDettaglio.Add($"{riga.Id}: RIFIUTATA dal gate ({esitiGate[riga.Id].Motivo}) — {criticiErratiEvitati} errori critici evitati.");
            }

            var righeAccettate = righe.Where(r => esitiGate[r.Id].Sufficiente).ToList();
            if (righeAccettate.Count == 0)
                continue;

            var praticaStore = new InMemoryPraticaStore();
            var tool = new EstraiDocumentoTool(
                new ContestoFisso(TenantId), NullLogger<EstraiDocumentoTool>.Instance, praticaStore,
                new ExtractorARiproduzione(righeAccettate.ToDictionary(r => r.Id, CampiRiprodotti)));

            var documenti = righeAccettate
                .Select(r => new DocumentoPratica(r.Id, Enum.Parse<TipoDocumento>(r.TipoDocumento), r.Id, "jpg", []))
                .ToList();
            await praticaStore.SaveAsync(new Pratica(praticaId, TenantId, Platea.DipendentePrivato, documenti));
            foreach (var r in righeAccettate)
                await praticaStore.SaveDocumentContentAsync(TenantId, r.Id, new MemoryStream([1])); // contenuto non usato dal fake extractor

            foreach (var r in righeAccettate)
            {
                await tool.ExecuteAsync(new AiToolCall
                {
                    FunctionName = EstraiDocumentoTool.Name,
                    CallId = $"call-{r.Id}",
                    ArgumentsJson = JsonSerializer.Serialize(new { pratica_id = praticaId, documento_id = r.Id }),
                });
            }

            var praticaFinale = await praticaStore.GetAsync(TenantId, praticaId);
            foreach (var r in righeAccettate)
            {
                var documentoFinale = praticaFinale!.Documenti.Single(d => d.Id == r.Id);
                foreach (var campoOriginale in r.Campi.Where(c => c.Critico && !c.Corretto))
                {
                    var campoFinale = documentoFinale.Campi.SingleOrDefault(c => c.Nome == campoOriginale.Nome);
                    var intercettatoOra = campoFinale?.Nota?.Contains("Da verificare", StringComparison.OrdinalIgnoreCase) == true;

                    if (intercettatoOra)
                    {
                        if (!campoOriginale.Intercettato)
                            interceptatiOraDaGateOFlag++;
                        righeDettaglio.Add($"{r.Id}: {campoOriginale.Nome} (atteso {campoOriginale.Atteso}, letto {campoOriginale.Effettivo}) — intercettato ({campoFinale?.Nota}).");
                    }
                    else
                    {
                        residuiSilenziosi.Add((praticaId, r.Id, campoOriginale.Nome, campoOriginale.Atteso ?? "null", campoOriginale.Effettivo ?? "null"));
                        righeDettaglio.Add($"{r.Id}: {campoOriginale.Nome} (atteso {campoOriginale.Atteso}, letto {campoOriginale.Effettivo}) — SILENZIOSAMENTE SBAGLIATO.");
                    }
                }
            }
        }

        var totaleCriticiErratiCorpus = report.Righe.Sum(r => r.Campi.Count(c => c.Critico && !c.Corretto));
        var totaleEvitatiDalGate = rifiutateDalGate.Sum(r => r.CriticiEvitati);

        ScriviReport(totaleCriticiErratiCorpus, totaleEvitatiDalGate, interceptatiOraDaGateOFlag, residuiSilenziosi, righeDettaglio);

        // Target §4.4: "~0", non necessariamente 0 esatto — un residuo va riportato onestamente con
        // la causa, non nascosto forzando l'assert. Qui il residuo atteso è il netto del certificato
        // di stipendio in D4/leggera (1659 vs 1650, scostamento 0.55%): sotto la tolleranza del 5% di
        // CrossDocumentReconciler e con NettoMensile a 2 fonti (busta+certificato), quindi né
        // cross-documento né fonte-unica lo intercettano — gap noto, fuori perimetro di questa fase
        // (richiederebbe abbassare la tolleranza, non aggiunto qui).
        Assert.True(residuiSilenziosi.Count <= 1,
            $"Residuo inatteso ({residuiSilenziosi.Count} > 1): {string.Join("; ", residuiSilenziosi.Select(r => $"{r.DocumentoId}.{r.Campo}"))}");
    }

    private static IReadOnlyList<CampoEstratto> CampiRiprodotti(RigaReport riga) =>
        riga.Campi
            .Where(c => c.Effettivo is not null || c.Confidence > 0)
            .Select(c => new CampoEstratto(
                c.Nome, c.Effettivo, c.Confidence, riga.Id,
                // Preserva lo stato "già intercettato dalla validazione di formato" del run originale
                // (checksum CF, plausibilità importi) — quella validazione gira dentro l'estrattore
                // reale (ConfidenzaComposita), non riprodotta qui: solo il suo ESITO (Confidence +
                // marcatore) va portato nella pratica ricostruita, non la logica.
                Nota: c.Intercettato ? "Da verificare: (validazione di formato, run originale)." : null))
            .ToList();

    private static void ScriviReport(
        int totaleCriticiErratiCorpus, int totaleEvitatiDalGate, int interceptatiOraDaGateOFlag,
        List<(string PraticaId, string DocumentoId, string Campo, string Atteso, string Effettivo)> residuiSilenziosi,
        List<string> dettaglio)
    {
        var reportsDir = Path.Combine(D4Root, "reports");
        Directory.CreateDirectory(reportsDir);

        var reportJson = new
        {
            descrizione = "R4 punto 3 (§4.4): errori critici del corpus D4 rimasti silenziosamente sbagliati dopo gate di qualità immagine + flag fonte-unica.",
            totaleCriticiErratiCorpus,
            evitatiDalGateQualita = totaleEvitatiDalGate,
            interceptatiOraDaGateOFlag,
            residuiSilenziosi = residuiSilenziosi.Select(r => new { r.PraticaId, r.DocumentoId, r.Campo, r.Atteso, r.Effettivo }),
            dettaglio,
        };
        File.WriteAllText(
            Path.Combine(reportsDir, "residuo-silenzioso-d4.json"),
            JsonSerializer.Serialize(reportJson, new JsonSerializerOptions { WriteIndented = true }));

        File.WriteAllText(
            Path.Combine(reportsDir, "residuo-silenzioso-d4.md"),
            $"""
            # Residuo silenzioso D4 (R4 punto 3, §4.4)

            Corpus D4 (18 immagini, 3 severità): {totaleCriticiErratiCorpus} errori critici totali nel
            run reale committato. Dopo gate di qualità immagine + flag fonte-unica:

            - Evitati dal gate di qualità (immagine rifiutata, mai estratta): {totaleEvitatiDalGate}
            - Intercettati ORA da gate/flag che prima passavano silenziosi: {interceptatiOraDaGateOFlag}
            - **Residuo silenzioso: {residuiSilenziosi.Count}**

            {(residuiSilenziosi.Count == 0
                ? "Nessun errore critico resta silenzioso su tutto il corpus D4."
                : string.Join("\n", residuiSilenziosi.Select(r => $"- `{r.DocumentoId}`.`{r.Campo}`: atteso `{r.Atteso}`, letto `{r.Effettivo}` — non catturato (vedi commento nel test per la causa nota).")))}

            ## Dettaglio per documento

            {string.Join("\n", dettaglio.Select(d => $"- {d}"))}
            """);
    }

    private static ReportD4 LeggiReport()
    {
        var json = File.ReadAllText(Path.Combine(D4Root, "reports", "certification-report-d4.json"));
        return JsonSerializer.Deserialize<ReportD4>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidOperationException("Report D4 non deserializzabile.");
    }

    private static Manifest LeggiManifest()
    {
        var json = File.ReadAllText(Path.Combine(D4Root, "manifest.json"));
        return JsonSerializer.Deserialize<Manifest>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidOperationException("Manifest D4 non deserializzabile.");
    }

    private static string TrovaRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "GECO.Omni.Cqs.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? Directory.GetCurrentDirectory();
    }
}
