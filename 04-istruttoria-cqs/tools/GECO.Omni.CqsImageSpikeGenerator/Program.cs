using System.Text.Json;
using GECO.Omni.Cqs;
using GECO.Omni.Cqs.Core;
using PDFtoImage;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using SkiaSharp;

// Spike immagini: genera ~5 varianti
// "foto" degradate (skew + rumore + compressione JPEG) di documenti reali, per dare un SEGNALE
// grezzo sul percorso immagine — non una certificazione (quella è D3/D4, R4, fuori perimetro qui).
// Dati interamente fittizi. Nessuna persona reale.
//
// Uso: dotnet run --project tools/GECO.Omni.CqsImageSpikeGenerator [-- <cartella-output>]
// Default: data/cqs-demo/corpus/spike-immagini (risolto risalendo alla repo root).

QuestPDF.Settings.License = LicenseType.Community;

var repoRoot = TrovaRepoRoot();
var outputRoot = args.Length > 0 ? args[0] : Path.Combine(repoRoot, "data", "cqs-demo", "corpus", "spike-immagini");
var sourceDir = Path.Combine(outputRoot, "source");
var degradedDir = Path.Combine(outputRoot, "degradate");
Directory.CreateDirectory(sourceDir);
Directory.CreateDirectory(degradedDir);

var d1ObisM01Pdf = Path.Combine(repoRoot, "data", "cqs-demo", "corpus", "D1", "obis-m", "obis-m-01.pdf");
var d1ObisM01GroundTruth = Path.Combine(repoRoot, "data", "cqs-demo", "corpus", "D1", "obis-m", "obis-m-01.ground-truth.json");

// --- 1. Genera il PDF nativo pulito della busta paga privata (non presente in D1: D1 copre solo
//     le 5 ancore; la busta paga è il "collo di bottiglia" per i dipendenti privati, §2/§5.1). ---
var bustaPagaCampi = new Dictionary<string, string?>
{
    ["RagioneSocialeDatore"] = "ACME SRL",
    ["PartitaIvaDatore"] = "01234567890",
    ["MatricolaInps"] = "9988776655",
    ["CodiceFiscale"] = "RSSMRA80A01H501U",
    ["MatricolaLavoratore"] = "M-4521",
    ["DataAssunzione"] = "2015-06-01",
    ["Qualifica"] = "Impiegato",
    ["Livello"] = "5",
    ["Ccnl"] = "Commercio",
    ["TipoContratto"] = "Tempo indeterminato",
    ["PeriodoCompetenza"] = "2026-06",
    ["RetribuzioneLorda"] = "2200.00",
    ["NettoMensile"] = "1650.00",
    ["TrattenuteInps"] = "350.00",
    ["TrattenuteIrpef"] = "200.00",
    ["CessioniODelegheInCorso"] = "0.00",
    ["TfrMaturato"] = "4800.00",
};

var bustaPagaPdfPath = Path.Combine(sourceDir, "busta-paga-privata.pdf");
RenderBustaPagaPdf(bustaPagaCampi, bustaPagaPdfPath);

var bustaPagaGroundTruth = new GroundTruth(
    TipoDocumento.BustaPaga.ToString(), "busta-paga-privata", "busta-paga-privata.pdf", "letter",
    "Mario Rossi", bustaPagaCampi);
File.WriteAllText(
    Path.Combine(sourceDir, "busta-paga-privata.ground-truth.json"),
    JsonSerializer.Serialize(bustaPagaGroundTruth, new JsonSerializerOptions { WriteIndented = true }));

Console.WriteLine($"Generato PDF sorgente: {bustaPagaPdfPath}");

// --- 2. Degrada: rasterizza + skew + rumore + compressione JPEG, con severità crescente. ---
(string Id, string Severita, double SkewGradi, double RumoreIntensita, int JpegQuality)[] presetBustaPaga =
[
    ("busta-paga-privata-leggera", "leggera", 2.0, 0.01, 75),
    ("busta-paga-privata-media", "media", 5.0, 0.03, 50),
    ("busta-paga-privata-forte", "forte", 9.0, 0.06, 30),
];

(string Id, string Severita, double SkewGradi, double RumoreIntensita, int JpegQuality)[] presetObisM =
[
    ("obis-m-leggera", "leggera", 2.0, 0.01, 75),
    ("obis-m-forte", "forte", 9.0, 0.06, 30),
];

var voci = new List<ManifestVoce>();

var bustaPagaBytes = File.ReadAllBytes(bustaPagaPdfPath);
foreach (var p in presetBustaPaga)
{
    var immaginePath = Path.Combine(degradedDir, $"{p.Id}.jpg");
    Degrada(bustaPagaBytes, p.SkewGradi, p.RumoreIntensita, p.JpegQuality, immaginePath);
    voci.Add(new ManifestVoce(
        p.Id, TipoDocumento.BustaPaga.ToString(), p.Severita, p.SkewGradi, p.RumoreIntensita, p.JpegQuality,
        "source/busta-paga-privata.pdf", "source/busta-paga-privata.ground-truth.json", $"degradate/{p.Id}.jpg"));
    Console.WriteLine($"Degradata: {p.Id} (skew={p.SkewGradi}°, rumore={p.RumoreIntensita}, jpeg={p.JpegQuality})");
}

if (!File.Exists(d1ObisM01Pdf))
    throw new InvalidOperationException($"Atteso il corpus D1 già generato: manca {d1ObisM01Pdf}. Esegui prima tools/GECO.Omni.CqsCorpusGenerator.");

var obisMBytes = File.ReadAllBytes(d1ObisM01Pdf);
foreach (var p in presetObisM)
{
    var immaginePath = Path.Combine(degradedDir, $"{p.Id}.jpg");
    Degrada(obisMBytes, p.SkewGradi, p.RumoreIntensita, p.JpegQuality, immaginePath);
    voci.Add(new ManifestVoce(
        p.Id, TipoDocumento.ObisM.ToString(), p.Severita, p.SkewGradi, p.RumoreIntensita, p.JpegQuality,
        "../D1/obis-m/obis-m-01.pdf", "../D1/obis-m/obis-m-01.ground-truth.json", $"degradate/{p.Id}.jpg"));
    Console.WriteLine($"Degradata: {p.Id} (skew={p.SkewGradi}°, rumore={p.RumoreIntensita}, jpeg={p.JpegQuality})");
}

var manifest = new Manifest(
    "Spike immagini (dopo R2) — segnale grezzo sul percorso immagine (D3/D4), non una " +
    "certificazione. Rendering PDF->PNG (PDFtoImage/SkiaSharp) + skew + rumore + ri-encoding JPEG " +
    "per simulare una foto da telefono. Dati interamente fittizi.",
    voci);
File.WriteAllText(
    Path.Combine(outputRoot, "manifest.json"),
    JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));

Console.WriteLine($"Manifest scritto in {Path.Combine(outputRoot, "manifest.json")} ({voci.Count} varianti degradate).");

static void RenderBustaPagaPdf(Dictionary<string, string?> campi, string path)
{
    var etichette = new Dictionary<string, string>
    {
        ["RagioneSocialeDatore"] = "Ragione sociale datore di lavoro",
        ["PartitaIvaDatore"] = "Partita IVA datore di lavoro",
        ["MatricolaInps"] = "Matricola INPS azienda",
        ["CodiceFiscale"] = "Codice fiscale",
        ["MatricolaLavoratore"] = "Matricola lavoratore",
        ["DataAssunzione"] = "Data assunzione",
        ["Qualifica"] = "Qualifica",
        ["Livello"] = "Livello",
        ["Ccnl"] = "CCNL applicato",
        ["TipoContratto"] = "Tipo contratto",
        ["PeriodoCompetenza"] = "Periodo di competenza",
        ["RetribuzioneLorda"] = "Retribuzione lorda",
        ["NettoMensile"] = "Netto mensile",
        ["TrattenuteInps"] = "Trattenute INPS",
        ["TrattenuteIrpef"] = "Trattenute IRPEF",
        ["CessioniODelegheInCorso"] = "Cessioni o deleghe in corso",
        ["TfrMaturato"] = "TFR maturato",
    };

    var campiOrdinati = DocumentExtractionSchemas.PerTipo(TipoDocumento.BustaPaga)
        .Select(s => (Etichetta: etichette[s.Nome], Valore: campi.GetValueOrDefault(s.Nome)))
        .Where(c => c.Valore is not null)
        .ToList();

    var pdfBytes = Document.Create(container =>
    {
        container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(2, Unit.Centimetre);
            page.DefaultTextStyle(x => x.FontSize(10).FontFamily("Arial"));

            page.Header().Column(col =>
            {
                col.Item().Text("ACME SRL").Bold().FontSize(14);
                col.Item().Text("Busta Paga — Cedolino mensile").FontSize(12).Italic();
                col.Item().PaddingTop(4).LineHorizontal(1);
            });

            page.Content().PaddingTop(10).Column(col =>
            {
                col.Item().Text("Cedolino paga di Mario Rossi, dipendente ACME SRL.");
                col.Item().PaddingTop(8);
                foreach (var (etichetta, valore) in campiOrdinati)
                {
                    col.Item().PaddingBottom(3).Row(row =>
                    {
                        row.ConstantItem(220).Text(etichetta).SemiBold();
                        row.RelativeItem().Text(valore);
                    });
                }
            });

            page.Footer().AlignCenter().Text("Documento sintetico spike-immagini · dati interamente fittizi");
        });
    }).GeneratePdf();

    File.WriteAllBytes(path, pdfBytes);
}

static void Degrada(byte[] pdfBytes, double skewGradi, double rumoreIntensita, int jpegQuality, string outputPath)
{
    using var bitmap = Conversion.ToImage(pdfBytes, page: 0, options: new RenderOptions(Dpi: 100));

    var diag = (int)Math.Ceiling(Math.Sqrt((double)bitmap.Width * bitmap.Width + (double)bitmap.Height * bitmap.Height));
    using var ruotata = new SKBitmap(diag, diag);
    using (var canvas = new SKCanvas(ruotata))
    {
        canvas.Clear(SKColors.White);
        canvas.Translate(diag / 2f, diag / 2f);
        canvas.RotateDegrees((float)skewGradi);
        canvas.Translate(-bitmap.Width / 2f, -bitmap.Height / 2f);
        canvas.DrawBitmap(bitmap, 0, 0);
    }

    // Rumore "sale e pepe" deterministico (seed fisso: la stessa variante degrada sempre allo
    // stesso modo — riproducibilità dello spike, non serve vera casualità).
    var rng = new Random(42);
    for (var y = 0; y < ruotata.Height; y++)
    {
        for (var x = 0; x < ruotata.Width; x++)
        {
            if (rng.NextDouble() > rumoreIntensita) continue;
            var chiaro = rng.NextDouble() > 0.5;
            ruotata.SetPixel(x, y, chiaro ? SKColors.White : SKColors.Black);
        }
    }

    using var jpegStream = new MemoryStream();
    ruotata.Encode(jpegStream, SKEncodedImageFormat.Jpeg, jpegQuality);
    File.WriteAllBytes(outputPath, jpegStream.ToArray());
}

static string TrovaRepoRoot()
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "GECO.Omni.Cqs.slnx")))
        dir = dir.Parent;
    return dir?.FullName ?? Directory.GetCurrentDirectory();
}

internal sealed record GroundTruth(
    string TipoDocumento, string Variante, string NomeFile, string Layout, string Persona,
    IReadOnlyDictionary<string, string?> CampiAttesi);

internal sealed record ManifestVoce(
    string Id, string TipoDocumento, string Severita, double SkewGradi, double RumoreIntensita, int JpegQuality,
    string SorgentePdf, string GroundTruthPath, string Immagine);

internal sealed record Manifest(string Descrizione, IReadOnlyList<ManifestVoce> Varianti);
