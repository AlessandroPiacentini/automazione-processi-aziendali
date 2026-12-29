using System.Text.Json;
using GECO.Omni.Cqs;
using GECO.Omni.Cqs.Core;
using PDFtoImage;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using SkiaSharp;

// Corpus immagini a scala (R4, dopo lo spike a 5 immagini): gradini D3 (scansioni pulite) e D4
// (foto: prospettiva, sfocatura, ombre, JPEG — 3 severità) della scala di fedeltà
//, sui tipi "collo di bottiglia"
// (busta paga privata in più layout, certificato di stipendio) e sulle ancore già in D1 (OBIS/M,
// Certificazione Unica, riusate per riferimento, non ricopiate). Dati interamente fittizi.
//
// Uso: dotnet run --project tools/GECO.Omni.CqsImageCorpusGenerator [-- <cartella-output-corpus>]
// Default: data/cqs-demo/corpus (risolto risalendo alla repo root) — scrive in <output>/D3 e <output>/D4.

QuestPDF.Settings.License = LicenseType.Community;

var repoRoot = TrovaRepoRoot();
var corpusRoot = args.Length > 0 ? args[0] : Path.Combine(repoRoot, "data", "cqs-demo", "corpus");
var d3Root = Path.Combine(corpusRoot, "D3");
var d4Root = Path.Combine(corpusRoot, "D4");
var sourceDir = Path.Combine(d3Root, "source"); // le sorgenti nuove vivono sotto D3 (generato per primo), D4 le referenzia
Directory.CreateDirectory(sourceDir);
Directory.CreateDirectory(Path.Combine(d3Root, "degradate"));
Directory.CreateDirectory(Path.Combine(d4Root, "degradate"));

var d1ObisM01Pdf = Path.Combine(repoRoot, "data", "cqs-demo", "corpus", "D1", "obis-m", "obis-m-01.pdf");
var d1CertificazioneUnica01Pdf = Path.Combine(repoRoot, "data", "cqs-demo", "corpus", "D1", "certificazione-unica", "certificazione-unica-01.pdf");
if (!File.Exists(d1ObisM01Pdf) || !File.Exists(d1CertificazioneUnica01Pdf))
    throw new InvalidOperationException("Atteso il corpus D1 già generato (tools/GECO.Omni.CqsCorpusGenerator) — mancano obis-m-01.pdf/certificazione-unica-01.pdf.");

// --- 1. Sorgenti nuove: busta paga privata (3 layout, stessa persona/dati — isola la variabile
//     "forma" dalla variabile "dati", stesso principio di D1) + certificato di stipendio (dati
//     coerenti con la busta paga: stesso NettoMensile/TfrMaturato, stessa persona). ---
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

var certificatoCampi = new Dictionary<string, string?>
{
    ["RagioneSocialeDatore"] = "ACME SRL",
    ["PartitaIvaDatore"] = "01234567890",
    ["FormaGiuridica"] = "S.r.l.",
    ["NumeroDipendenti"] = "42",
    ["AnzianitaAzienda"] = "15 anni",
    ["MatricolaLavoratore"] = "M-4521",
    ["DataAssunzione"] = "2015-06-01",
    ["TipoContratto"] = "Tempo indeterminato",
    ["Qualifica"] = "Impiegato",
    ["Ccnl"] = "Commercio",
    ["NettoMensile"] = "1650.00", // coerente con la busta paga
    ["NumeroMensilita"] = "13",
    ["RetribuzioneLordaAnnua"] = "28600.00",
    ["QuotaCedibileDisponibile"] = "330.00",
    ["QuotaGiaImpegnata"] = "0.00",
    ["CessioniODelegheInCorso"] = "0.00",
    ["TfrMaturato"] = "4800.00", // coerente con la busta paga
    ["ImpegnoDatoreTrattenute"] = "Sì, sottoscritto dal titolare",
};

var etichetteBustaPaga = new Dictionary<string, string>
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

var etichetteCertificato = new Dictionary<string, string>
{
    ["RagioneSocialeDatore"] = "Ragione sociale datore di lavoro",
    ["PartitaIvaDatore"] = "Partita IVA datore di lavoro",
    ["FormaGiuridica"] = "Forma giuridica",
    ["NumeroDipendenti"] = "Numero dipendenti",
    ["AnzianitaAzienda"] = "Anzianità azienda",
    ["MatricolaLavoratore"] = "Matricola lavoratore",
    ["DataAssunzione"] = "Data assunzione",
    ["TipoContratto"] = "Tipo contratto",
    ["Qualifica"] = "Qualifica",
    ["Ccnl"] = "CCNL applicato",
    ["NettoMensile"] = "Netto mensile",
    ["NumeroMensilita"] = "Numero mensilità",
    ["RetribuzioneLordaAnnua"] = "Retribuzione lorda annua",
    ["QuotaCedibileDisponibile"] = "Quota cedibile disponibile",
    ["QuotaGiaImpegnata"] = "Quota già impegnata",
    ["CessioniODelegheInCorso"] = "Cessioni o deleghe in corso",
    ["TfrMaturato"] = "TFR maturato",
    ["ImpegnoDatoreTrattenute"] = "Impegno datore trattenute",
};

(string Variante, string Layout)[] layoutBustaPaga =
[
    ("busta-paga-privata-letter", "letter"),
    ("busta-paga-privata-table", "table"),
    ("busta-paga-privata-compact", "compact"),
];

var sorgenti = new List<(string Variante, string TipoDoc, string PdfPathRelativoAlCorpus, string GroundTruthPathRelativoAlCorpus)>();

foreach (var (variante, layout) in layoutBustaPaga)
{
    var pdfPath = Path.Combine(sourceDir, $"{variante}.pdf");
    RenderDocumentoPdf(
        "ACME SRL", "Busta Paga — Cedolino mensile", "Cedolino paga di Mario Rossi, dipendente ACME SRL.",
        layout, TipoDocumento.BustaPaga, etichetteBustaPaga, bustaPagaCampi, pdfPath);
    ScriviGroundTruth(TipoDocumento.BustaPaga, variante, layout, "Mario Rossi", bustaPagaCampi, Path.Combine(sourceDir, $"{variante}.ground-truth.json"));
    sorgenti.Add((variante, TipoDocumento.BustaPaga.ToString(), $"D3/source/{variante}.pdf", $"D3/source/{variante}.ground-truth.json"));
    Console.WriteLine($"Generato sorgente {variante} (layout={layout})");
}

const string varianteCertificato = "certificato-stipendio-privato";
var certificatoPdfPath = Path.Combine(sourceDir, $"{varianteCertificato}.pdf");
RenderDocumentoPdf(
    "ACME SRL", "Certificato di Stipendio e Quota Cedibile", "Certificato per Mario Rossi, dipendente ACME SRL, ai fini della cessione del quinto.",
    "letter", TipoDocumento.CertificatoStipendioQuotaCedibile, etichetteCertificato, certificatoCampi, certificatoPdfPath);
ScriviGroundTruth(TipoDocumento.CertificatoStipendioQuotaCedibile, varianteCertificato, "letter", "Mario Rossi", certificatoCampi, Path.Combine(sourceDir, $"{varianteCertificato}.ground-truth.json"));
sorgenti.Add((varianteCertificato, TipoDocumento.CertificatoStipendioQuotaCedibile.ToString(), $"D3/source/{varianteCertificato}.pdf", $"D3/source/{varianteCertificato}.ground-truth.json"));
Console.WriteLine($"Generato sorgente {varianteCertificato} (layout=letter)");

// --- 2. Sorgenti riusate da D1 (le ancore: nessuna nuova generazione, solo riferimento). ---
sorgenti.Add(("obis-m-01", TipoDocumento.ObisM.ToString(), "D1/obis-m/obis-m-01.pdf", "D1/obis-m/obis-m-01.ground-truth.json"));
sorgenti.Add(("certificazione-unica-01", TipoDocumento.CertificazioneUnica.ToString(), "D1/certificazione-unica/certificazione-unica-01.pdf", "D1/certificazione-unica/certificazione-unica-01.ground-truth.json"));

// --- 3. Degrada ogni sorgente: D3 (1 "scansione pulita") + D4 (3 severità "foto"). ---
var presetD3 = new DegradazionePreset("pulita", Dpi: 200, SkewGradi: 0.5, SkewXAffine: 0.0, BlurSigma: 0.0, OmbraIntensita: 0.0, RumoreIntensita: 0.002, JpegQuality: 92);
DegradazionePreset[] presetD4 =
[
    new("leggera", Dpi: 100, SkewGradi: 3.0, SkewXAffine: 0.03, BlurSigma: 0.35, OmbraIntensita: 0.08, RumoreIntensita: 0.012, JpegQuality: 72),
    new("media", Dpi: 100, SkewGradi: 5.0, SkewXAffine: 0.06, BlurSigma: 0.7, OmbraIntensita: 0.15, RumoreIntensita: 0.025, JpegQuality: 55),
    new("forte", Dpi: 100, SkewGradi: 8.0, SkewXAffine: 0.10, BlurSigma: 1.2, OmbraIntensita: 0.22, RumoreIntensita: 0.045, JpegQuality: 38),
];

var vociD3 = new List<ManifestVoce>();
var vociD4 = new List<ManifestVoce>();

foreach (var (variante, tipoDoc, pdfPathRelativoAlCorpus, groundTruthPathRelativoAlCorpus) in sorgenti)
{
    var pdfBytes = File.ReadAllBytes(Path.Combine(corpusRoot, pdfPathRelativoAlCorpus.Replace('/', Path.DirectorySeparatorChar)));

    var idD3 = $"{variante}-d3-pulita";
    var immagineD3 = Path.Combine(d3Root, "degradate", $"{idD3}.jpg");
    Degrada(pdfBytes, presetD3, immagineD3);
    vociD3.Add(new ManifestVoce(
        idD3, tipoDoc, presetD3.Severita, presetD3.SkewGradi, presetD3.SkewXAffine, presetD3.BlurSigma, presetD3.OmbraIntensita, presetD3.RumoreIntensita, presetD3.JpegQuality,
        "../" + pdfPathRelativoAlCorpus, "../" + groundTruthPathRelativoAlCorpus, $"degradate/{idD3}.jpg"));
    Console.WriteLine($"D3 {idD3}");

    foreach (var preset in presetD4)
    {
        var idD4 = $"{variante}-d4-{preset.Severita}";
        var immagineD4 = Path.Combine(d4Root, "degradate", $"{idD4}.jpg");
        Degrada(pdfBytes, preset, immagineD4);
        vociD4.Add(new ManifestVoce(
            idD4, tipoDoc, preset.Severita, preset.SkewGradi, preset.SkewXAffine, preset.BlurSigma, preset.OmbraIntensita, preset.RumoreIntensita, preset.JpegQuality,
            "../" + pdfPathRelativoAlCorpus, "../" + groundTruthPathRelativoAlCorpus, $"degradate/{idD4}.jpg"));
        Console.WriteLine($"D4 {idD4}");
    }
}

File.WriteAllText(
    Path.Combine(d3Root, "manifest.json"),
    JsonSerializer.Serialize(new Manifest("D3 — scansioni pulite (buona qualità): gradino 3 della scala di fedeltà, §5.1. Dati interamente fittizi.", vociD3), new JsonSerializerOptions { WriteIndented = true }));
File.WriteAllText(
    Path.Combine(d4Root, "manifest.json"),
    JsonSerializer.Serialize(new Manifest("D4 — foto storte e rumorose (prospettiva, sfocatura, ombre, JPEG, 3 severità): gradino 4 della scala di fedeltà, §5.1. Dati interamente fittizi.", vociD4), new JsonSerializerOptions { WriteIndented = true }));

Console.WriteLine($"D3: {vociD3.Count} immagini, manifest in {Path.Combine(d3Root, "manifest.json")}");
Console.WriteLine($"D4: {vociD4.Count} immagini, manifest in {Path.Combine(d4Root, "manifest.json")}");

static void RenderDocumentoPdf(
    string emittente, string titolo, string introTesto, string layout, TipoDocumento tipo,
    Dictionary<string, string> etichette, Dictionary<string, string?> campi, string outputPath)
{
    var campiOrdinati = DocumentExtractionSchemas.PerTipo(tipo)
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
                col.Item().Text(emittente).Bold().FontSize(14);
                col.Item().Text(titolo).FontSize(12).Italic();
                col.Item().PaddingTop(4).LineHorizontal(1);
            });

            page.Content().PaddingTop(10).Element(c =>
            {
                switch (layout)
                {
                    case "letter": RenderLayoutLetter(c, introTesto, campiOrdinati); break;
                    case "table": RenderLayoutTabella(c, campiOrdinati); break;
                    case "compact": RenderLayoutCompatto(c, campiOrdinati); break;
                    default: throw new InvalidOperationException($"Layout sconosciuto: {layout}");
                }
            });

            page.Footer().AlignCenter().Text("Documento sintetico D3/D4 · dati interamente fittizi");
        });
    }).GeneratePdf();

    File.WriteAllBytes(outputPath, pdfBytes);
}

static void RenderLayoutLetter(QuestPDF.Infrastructure.IContainer container, string introTesto, List<(string Etichetta, string? Valore)> campi)
{
    container.Column(col =>
    {
        col.Item().Text(introTesto);
        col.Item().PaddingTop(8);
        foreach (var (etichetta, valore) in campi)
        {
            if (valore is null) continue;
            col.Item().PaddingBottom(3).Row(row =>
            {
                row.ConstantItem(220).Text(etichetta).SemiBold();
                row.RelativeItem().Text(valore);
            });
        }
    });
}

static void RenderLayoutTabella(QuestPDF.Infrastructure.IContainer container, List<(string Etichetta, string? Valore)> campi)
{
    container.Table(table =>
    {
        table.ColumnsDefinition(c =>
        {
            c.RelativeColumn(2);
            c.RelativeColumn(3);
        });

        table.Header(header =>
        {
            header.Cell().Background(Colors.Grey.Lighten2).Padding(4).Text("Campo").Bold();
            header.Cell().Background(Colors.Grey.Lighten2).Padding(4).Text("Valore").Bold();
        });

        var riga = 0;
        foreach (var (etichetta, valore) in campi)
        {
            if (valore is null) continue;
            var sfondo = riga++ % 2 == 0 ? Colors.White : Colors.Grey.Lighten4;
            table.Cell().Background(sfondo).Padding(4).Text(etichetta);
            table.Cell().Background(sfondo).Padding(4).Text(valore);
        }
    });
}

static void RenderLayoutCompatto(QuestPDF.Infrastructure.IContainer container, List<(string Etichetta, string? Valore)> campi)
{
    container.DefaultTextStyle(x => x.FontSize(8)).Row(row =>
    {
        var valorizzati = campi.Where(c => c.Valore is not null).ToList();
        var meta = (valorizzati.Count + 1) / 2;

        row.RelativeItem().Column(col =>
        {
            foreach (var (etichetta, valore) in valorizzati.Take(meta))
                col.Item().PaddingBottom(2).Text($"{etichetta.ToUpperInvariant()}: {valore}");
        });
        row.RelativeItem().Column(col =>
        {
            foreach (var (etichetta, valore) in valorizzati.Skip(meta))
                col.Item().PaddingBottom(2).Text($"{etichetta.ToUpperInvariant()}: {valore}");
        });
    });
}

static void ScriviGroundTruth(TipoDocumento tipo, string variante, string layout, string persona, Dictionary<string, string?> campi, string outputPath)
{
    var groundTruth = new GroundTruth(tipo.ToString(), variante, $"{variante}.pdf", layout, persona, campi);
    File.WriteAllText(outputPath, JsonSerializer.Serialize(groundTruth, new JsonSerializerOptions { WriteIndented = true }));
}

/// <summary>
/// Degrada un PDF nativo a foto/scansione: rasterizza (PDFtoImage), poi skew (rotazione) + skew
/// affine (approssimazione di prospettiva — non un'omografia proiettiva vera, un taglio deliberato
/// per restare in SkiaSharp senza calcolare a mano una matrice 4-punti) + sfocatura gaussiana +
/// ombra (gradiente lineare semi-trasparente) + rumore sale-e-pepe + ri-encoding JPEG.
/// </summary>
static void Degrada(byte[] pdfBytes, DegradazionePreset preset, string outputPath)
{
    using var bitmap = Conversion.ToImage(pdfBytes, page: 0, options: new RenderOptions(Dpi: preset.Dpi));

    var diag = (int)Math.Ceiling(Math.Sqrt((double)bitmap.Width * bitmap.Width + (double)bitmap.Height * bitmap.Height) * 1.15);
    using var trasformata = new SKBitmap(diag, diag);
    using (var canvas = new SKCanvas(trasformata))
    {
        canvas.Clear(SKColors.White);
        canvas.Translate(diag / 2f, diag / 2f);
        canvas.RotateDegrees((float)preset.SkewGradi);
        if (preset.SkewXAffine != 0)
        {
            var skew = SKMatrix.CreateSkew((float)preset.SkewXAffine, 0);
            canvas.Concat(in skew);
        }
        canvas.Translate(-bitmap.Width / 2f, -bitmap.Height / 2f);

        using var paint = new SKPaint();
        if (preset.BlurSigma > 0)
            paint.ImageFilter = SKImageFilter.CreateBlur((float)preset.BlurSigma, (float)preset.BlurSigma);
        canvas.DrawBitmap(bitmap, 0, 0, paint);

        if (preset.OmbraIntensita > 0)
        {
            // Ombra concentrata in un angolo (in basso a destra, lontano dall'intestazione/dai
            // primi campi in alto a sinistra dove si concentra il contenuto) e con un alpha
            // massimo contenuto — deve restare leggibile "con difficoltà", non lavare la pagina.
            using var shader = SKShader.CreateRadialGradient(
                new SKPoint(diag * 0.85f, diag * 0.85f), diag * 0.9f,
                [SKColors.Black.WithAlpha((byte)(preset.OmbraIntensita * 110)), SKColors.Black.WithAlpha(0)],
                null, SKShaderTileMode.Clamp);
            using var paintOmbra = new SKPaint { Shader = shader };
            canvas.DrawRect(new SKRect(0, 0, diag, diag), paintOmbra);
        }
    }

    // Rumore "sale e pepe" deterministico (seed fisso: la stessa variante degrada sempre allo
    // stesso modo — riproducibilità del corpus, non serve vera casualità).
    var rng = new Random(42);
    for (var y = 0; y < trasformata.Height; y++)
    {
        for (var x = 0; x < trasformata.Width; x++)
        {
            if (rng.NextDouble() > preset.RumoreIntensita) continue;
            var chiaro = rng.NextDouble() > 0.5;
            trasformata.SetPixel(x, y, chiaro ? SKColors.White : SKColors.Black);
        }
    }

    using var jpegStream = new MemoryStream();
    trasformata.Encode(jpegStream, SKEncodedImageFormat.Jpeg, preset.JpegQuality);
    File.WriteAllBytes(outputPath, jpegStream.ToArray());
}

static string TrovaRepoRoot()
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "GECO.Omni.Cqs.slnx")))
        dir = dir.Parent;
    return dir?.FullName ?? Directory.GetCurrentDirectory();
}

internal sealed record DegradazionePreset(
    string Severita, int Dpi, double SkewGradi, double SkewXAffine, double BlurSigma, double OmbraIntensita, double RumoreIntensita, int JpegQuality);

internal sealed record GroundTruth(
    string TipoDocumento, string Variante, string NomeFile, string Layout, string Persona,
    IReadOnlyDictionary<string, string?> CampiAttesi);

internal sealed record ManifestVoce(
    string Id, string TipoDocumento, string Severita, double SkewGradi, double SkewXAffine, double BlurSigma,
    double OmbraIntensita, double RumoreIntensita, int JpegQuality, string SorgentePdf, string GroundTruthPath, string Immagine);

internal sealed record Manifest(string Descrizione, IReadOnlyList<ManifestVoce> Varianti);
