using System.Text.Json;
using GECO.Omni.Cqs;
using GECO.Omni.Cqs.Core;
using GECO.Omni.Memory.Documents.Parsers;
using Xunit;

namespace GECO.Omni.Cqs.Core.Tests.Corpus;

/// <summary>
/// Guardia d'integrità per il corpus sintetico D1 (<c>data/cqs-demo/corpus/D1</c>, R1 di
/// <c>docs/plans/cqs-readiness-e-certificazione.md</c>) — non l'harness di misura (R2, non ancora
/// costruito): qui si verifica solo che il corpus sia strutturalmente coerente (manifest, ground
/// truth allineato allo schema reale, PDF davvero nativi e leggibili dal parser giusto), non
/// l'accuratezza dell'estrazione LLM.
/// </summary>
public class CorpusD1Tests
{
    private static readonly string CorpusRoot = Path.Combine(TrovaRepoRoot(), "data", "cqs-demo", "corpus", "D1");

    private sealed record ManifestVoce(
        string TipoDocumento, string TipoSlug, string Variante, string Layout, string PdfPath, string GroundTruthPath);

    private sealed record Manifest(string Gradino, string Descrizione, IReadOnlyList<ManifestVoce> Generato);

    private sealed record GroundTruth(
        string TipoDocumento, string Variante, string NomeFile, string Layout, string Persona,
        IReadOnlyDictionary<string, string?> CampiAttesi);

    [Fact]
    public void Manifest_elenca_cinque_varianti_per_ciascuno_dei_cinque_tipi_ancora()
    {
        var manifest = LeggiManifest();

        var tipiAttesi = new[]
        {
            TipoDocumento.ObisM, TipoDocumento.ComunicazioneCedibilitaInps,
            TipoDocumento.AllegatoB1Noipa, TipoDocumento.CertificazioneUnica, TipoDocumento.Secci,
        };

        Assert.Equal(25, manifest.Generato.Count);
        foreach (var tipo in tipiAttesi)
            Assert.Equal(5, manifest.Generato.Count(v => v.TipoDocumento == tipo.ToString()));
    }

    [Fact]
    public void Ogni_voce_del_manifest_ha_pdf_e_ground_truth_su_disco()
    {
        var manifest = LeggiManifest();

        foreach (var voce in manifest.Generato)
        {
            Assert.True(File.Exists(Path.Combine(CorpusRoot, voce.PdfPath)), $"Manca il PDF: {voce.PdfPath}");
            Assert.True(File.Exists(Path.Combine(CorpusRoot, voce.GroundTruthPath)), $"Manca il ground truth: {voce.GroundTruthPath}");
        }
    }

    [Fact]
    public void Ground_truth_usa_esattamente_i_campi_dello_schema_reale_del_tipo()
    {
        var manifest = LeggiManifest();

        foreach (var voce in manifest.Generato)
        {
            var tipo = Enum.Parse<TipoDocumento>(voce.TipoDocumento);
            var groundTruth = LeggiGroundTruth(voce);

            var campiSchema = DocumentExtractionSchemas.PerTipo(tipo).Select(c => c.Nome).ToHashSet();
            Assert.Equal(campiSchema, groundTruth.CampiAttesi.Keys.ToHashSet());

            // I campi obbligatori dello schema non possono essere assenti nel ground truth di un
            // documento D1 "pulito" — è proprio quello che il gradino D1 mette alla prova (§5.1).
            foreach (var campoObbligatorio in DocumentExtractionSchemas.PerTipo(tipo).Where(c => c.Obbligatorio))
                Assert.False(
                    string.IsNullOrEmpty(groundTruth.CampiAttesi[campoObbligatorio.Nome]),
                    $"{voce.Variante}: campo obbligatorio '{campoObbligatorio.Nome}' assente dal ground truth.");
        }
    }

    /// <summary>
    /// Lega esplicitamente R0 a R1: ogni PDF del corpus deve essere un PDF nativo vero, instradato
    /// da <see cref="CompositeDocumentParser"/> al <see cref="PdfDocumentParser"/> (non un fallback
    /// su <see cref="PlainTextDocumentParser"/>), e il testo estratto deve contenere i valori attesi
    /// dal ground truth — non solo "esiste un file .pdf".
    /// </summary>
    [Fact]
    public async Task Ogni_pdf_del_corpus_e_nativo_e_riporta_i_valori_del_ground_truth()
    {
        var parser = new CompositeDocumentParser([new PlainTextDocumentParser(), new PdfDocumentParser()]);
        var manifest = LeggiManifest();

        foreach (var voce in manifest.Generato)
        {
            var groundTruth = LeggiGroundTruth(voce);
            await using var stream = File.OpenRead(Path.Combine(CorpusRoot, voce.PdfPath));

            var parsed = await parser.ParseAsync(stream, sourceUri: voce.PdfPath);

            Assert.DoesNotContain("%PDF", parsed.FullText);
            foreach (var (nome, valore) in groundTruth.CampiAttesi)
            {
                if (string.IsNullOrEmpty(valore)) continue;
                Assert.True(
                    parsed.FullText.Contains(valore, StringComparison.Ordinal),
                    $"{voce.Variante}: valore atteso '{valore}' (campo '{nome}') non trovato nel testo estratto.");
            }
        }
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
