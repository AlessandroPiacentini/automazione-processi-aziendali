using System.Text.Json;
using GECO.Omni.Cqs;
using GECO.Omni.Cqs.Core;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

// Genera il corpus sintetico D1 (gradino 1 della scala di fedeltà, docs/plans/cqs-readiness-e-certificazione.md
// §5.1): PDF nativi puliti delle "ancore" (OBIS/M, comunicazione cedibilità INPS, Allegato B1 NoiPA, CU, SECCI),
// ognuno con dati interamente fittizi e un file di ground truth accanto. Nessuna persona reale.
//
// Uso: dotnet run --project tools/GECO.Omni.CqsCorpusGenerator [-- <cartella-output>]
// Default output: data/cqs-demo/corpus/D1 (risolto risalendo dalla cartella di lavoro fino alla repo root).

QuestPDF.Settings.License = LicenseType.Community;

var outputRoot = args.Length > 0 ? args[0] : Path.Combine(TrovaRepoRoot(), "data", "cqs-demo", "corpus", "D1");
Directory.CreateDirectory(outputRoot);

var manifestVoci = new List<ManifestVoce>();

foreach (var doc in CorpusD1.Documenti())
{
    var cartellaTipo = Path.Combine(outputRoot, doc.TipoSlug);
    Directory.CreateDirectory(cartellaTipo);

    var pdfPath = Path.Combine(cartellaTipo, $"{doc.Variante}.pdf");
    var groundTruthPath = Path.Combine(cartellaTipo, $"{doc.Variante}.ground-truth.json");

    RenderPdf(doc, pdfPath);
    ScriviGroundTruth(doc, groundTruthPath);

    manifestVoci.Add(new ManifestVoce(
        doc.Tipo.ToString(), doc.TipoSlug, doc.Variante, doc.Layout,
        $"{doc.TipoSlug}/{doc.Variante}.pdf", $"{doc.TipoSlug}/{doc.Variante}.ground-truth.json"));

    Console.WriteLine($"Generato {doc.TipoSlug}/{doc.Variante} (layout={doc.Layout})");
}

var manifest = new Manifest(
    Gradino: "D1",
    Descrizione: "PDF nativi puliti delle ancore (OBIS/M, comunicazione cedibilità INPS, Allegato B1 NoiPA, CU, SECCI) — dati interamente fittizi, nessuna persona reale.",
    Generato: manifestVoci);

File.WriteAllText(
    Path.Combine(outputRoot, "manifest.json"),
    JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));

Console.WriteLine($"Manifest scritto in {Path.Combine(outputRoot, "manifest.json")} ({manifestVoci.Count} documenti).");

static string TrovaRepoRoot()
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "GECO.Omni.Cqs.slnx")))
        dir = dir.Parent;
    return dir?.FullName ?? Directory.GetCurrentDirectory();
}

static void RenderPdf(DocumentoSpec doc, string path)
{
    var campiOrdinati = DocumentExtractionSchemas.PerTipo(doc.Tipo)
        .Select(schema => (schema.Nome, Etichetta: EtichetteCampi.Di(schema.Nome), Valore: doc.Campi.GetValueOrDefault(schema.Nome)))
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
                col.Item().Text(doc.Emittente).Bold().FontSize(14);
                col.Item().Text(doc.Titolo).FontSize(12).Italic();
                col.Item().PaddingTop(4).LineHorizontal(1);
            });

            page.Content().PaddingTop(10).Element(c =>
            {
                switch (doc.Layout)
                {
                    case "letter": RenderLayoutLetter(c, doc, campiOrdinati); break;
                    case "table": RenderLayoutTabella(c, campiOrdinati); break;
                    case "compact": RenderLayoutCompatto(c, campiOrdinati); break;
                    default: throw new InvalidOperationException($"Layout sconosciuto: {doc.Layout}");
                }
            });

            page.Footer().AlignCenter().Text($"Documento sintetico D1 · {doc.Variante} · dati interamente fittizi");
        });
    }).GeneratePdf();

    File.WriteAllBytes(path, pdfBytes);
}

static void RenderLayoutLetter(IContainer container, DocumentoSpec doc, List<(string Nome, string Etichetta, string? Valore)> campi)
{
    container.Column(col =>
    {
        col.Item().Text(doc.IntroLettera);
        col.Item().PaddingTop(8);
        foreach (var (_, etichetta, valore) in campi)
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

static void RenderLayoutTabella(IContainer container, List<(string Nome, string Etichetta, string? Valore)> campi)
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
        foreach (var (_, etichetta, valore) in campi)
        {
            if (valore is null) continue;
            var sfondo = riga++ % 2 == 0 ? Colors.White : Colors.Grey.Lighten4;
            table.Cell().Background(sfondo).Padding(4).Text(etichetta);
            table.Cell().Background(sfondo).Padding(4).Text(valore);
        }
    });
}

static void RenderLayoutCompatto(IContainer container, List<(string Nome, string Etichetta, string? Valore)> campi)
{
    container.DefaultTextStyle(x => x.FontSize(8)).Row(row =>
    {
        var valorizzati = campi.Where(c => c.Valore is not null).ToList();
        var meta = (valorizzati.Count + 1) / 2;

        row.RelativeItem().Column(col =>
        {
            foreach (var (_, etichetta, valore) in valorizzati.Take(meta))
                col.Item().PaddingBottom(2).Text($"{etichetta.ToUpperInvariant()}: {valore}");
        });
        row.RelativeItem().Column(col =>
        {
            foreach (var (_, etichetta, valore) in valorizzati.Skip(meta))
                col.Item().PaddingBottom(2).Text($"{etichetta.ToUpperInvariant()}: {valore}");
        });
    });
}

static void ScriviGroundTruth(DocumentoSpec doc, string path)
{
    var schema = DocumentExtractionSchemas.PerTipo(doc.Tipo);
    var campiAttesi = schema.ToDictionary(s => s.Nome, s => doc.Campi.GetValueOrDefault(s.Nome));

    var groundTruth = new GroundTruth(
        TipoDocumento: doc.Tipo.ToString(),
        Variante: doc.Variante,
        NomeFile: $"{doc.Variante}.pdf",
        Layout: doc.Layout,
        Persona: doc.Persona,
        CampiAttesi: campiAttesi);

    File.WriteAllText(path, JsonSerializer.Serialize(groundTruth, new JsonSerializerOptions { WriteIndented = true }));
}

/// <summary>Una singola voce del corpus: tipo, variante, layout e i valori "vero" da cui sia il PDF sia il ground truth sono derivati (unica fonte, non due liste che possono disallinearsi).</summary>
internal sealed record DocumentoSpec(
    TipoDocumento Tipo, string TipoSlug, string Titolo, string Emittente, string IntroLettera,
    string Variante, string Layout, string Persona, IReadOnlyDictionary<string, string?> Campi);

internal sealed record GroundTruth(
    string TipoDocumento, string Variante, string NomeFile, string Layout, string Persona,
    IReadOnlyDictionary<string, string?> CampiAttesi);

internal sealed record ManifestVoce(
    string TipoDocumento, string TipoSlug, string Variante, string Layout, string PdfPath, string GroundTruthPath);

internal sealed record Manifest(string Gradino, string Descrizione, IReadOnlyList<ManifestVoce> Generato);

/// <summary>Etichette in italiano per i campi degli schemi coinvolti nel corpus D1 — non un mapping generico riusabile, solo i nomi che compaiono in <see cref="DocumentExtractionSchemas"/> per i cinque tipi ancora.</summary>
internal static class EtichetteCampi
{
    private static readonly Dictionary<string, string> Mappa = new()
    {
        ["CodiceFiscale"] = "Codice fiscale",
        ["NumeroPensione"] = "Numero pensione",
        ["CategoriaPensione"] = "Categoria pensione",
        ["Decorrenza"] = "Decorrenza",
        ["ImportoLordoMensile"] = "Importo lordo mensile",
        ["NettoMensile"] = "Netto mensile",
        ["Tredicesima"] = "Tredicesima",
        ["RitenuteIrpef"] = "Ritenute IRPEF",
        ["Addizionali"] = "Addizionali regionali/comunali",
        ["Detrazioni"] = "Detrazioni",
        ["QuotaCedibile"] = "Quota cedibile",
        ["QuotaPignorabile"] = "Quota pignorabile",
        ["CessioniODelegheInCorso"] = "Cessioni o deleghe in corso",
        ["RagioneSocialeFinanziaria"] = "Ragione sociale finanziaria",
        ["ImportoFinanziamento"] = "Importo finanziamento",
        ["DurataMesi"] = "Durata (mesi)",
        ["ImportoRata"] = "Importo rata",
        ["StatoGiuridico"] = "Stato giuridico",
        ["Anzianita"] = "Anzianità di servizio",
        ["Inquadramento"] = "Inquadramento",
        ["QuotaCedibileAttestata"] = "Quota cedibile attestata",
        ["ValiditaGiorni"] = "Validità (giorni)",
        ["CodiceFiscaleSostituto"] = "Codice fiscale sostituto d'imposta",
        ["RedditoLavoroDipendenteIndeterminato"] = "Reddito lavoro dipendente a tempo indeterminato",
        ["RedditoLavoroDipendenteDeterminato"] = "Reddito lavoro dipendente a tempo determinato",
        ["GiorniDetrazioni"] = "Giorni per detrazioni",
        ["ImponibilePrevidenziale"] = "Imponibile previdenziale",
        ["ContributiPrevidenziali"] = "Contributi previdenziali",
        ["TfrAltreIndennita"] = "TFR e altre indennità",
        ["RedditoPensione"] = "Reddito da pensione",
        ["Finanziatore"] = "Finanziatore",
        ["Intermediario"] = "Intermediario del credito",
        ["NumeroIscrizioneOam"] = "N. iscrizione OAM",
        ["ImportoTotaleCredito"] = "Importo totale del credito",
        ["ImportoTotaleDovuto"] = "Importo totale dovuto",
        ["Tan"] = "TAN",
        ["TaegIsc"] = "TAEG/ISC",
        ["NumeroRate"] = "Numero rate",
        ["Scadenza"] = "Scadenza",
        ["Spese"] = "Spese",
        ["CondizioniEstinzioneAnticipata"] = "Condizioni di estinzione anticipata",
        ["IbanErogazione"] = "IBAN di erogazione",
    };

    public static string Di(string nomeCampo) =>
        Mappa.TryGetValue(nomeCampo, out var etichetta)
            ? etichetta
            : throw new InvalidOperationException($"Manca l'etichetta italiana per il campo '{nomeCampo}'.");
}

/// <summary>Le 25 voci del corpus D1: 5 persone fittizie riusate coerentemente attraverso i cinque tipi di documento (stessi dati di pensione tra OBIS/M e comunicazione di cedibilità INPS, per coerenza cross-documento), 3 layout alternati per variante.</summary>
internal static class CorpusD1
{
    private static readonly string[] Layout = ["letter", "table", "compact", "letter", "table"];

    public static IEnumerable<DocumentoSpec> Documenti()
    {
        foreach (var d in ObisMEComunicazioneCedibilita()) yield return d;
        foreach (var d in AllegatoB1()) yield return d;
        foreach (var d in CertificazioneUnica()) yield return d;
        foreach (var d in Secci()) yield return d;
    }

    private static IEnumerable<DocumentoSpec> ObisMEComunicazioneCedibilita()
    {
        // Stessa pensione, stessi valori: OBIS/M (cedolino mensile) e comunicazione di cedibilità
        // INPS (attestazione AP107) descrivono la stessa persona nello stesso periodo.
        (string Persona, string Cf, string NumeroPensione, string Categoria, string Decorrenza,
         string Lordo, string Netto, string Tredicesima, string Irpef, string Addiz, string Detr,
         string QuotaCed, string QuotaPign, string Cessioni)[] pensioni =
        [
            ("Anna Bianchi", "BNCNNA60A41H501N", "IT1234567A", "VO", "2015-03-01", "1200.00", "950.00", "950.00", "210.50", "15.30", "40.00", "190.00", "0.00", "0.00"),
            ("Luca Moretti", "MRTLCU75B15F205O", "IT2345678B", "IO", "2018-07-01", "1450.00", "1120.00", "1120.00", "260.00", "18.00", "35.00", "224.00", "0.00", "0.00"),
            ("Sara Conti", "CNTSRA82D50G273N", "IT3456789C", "SO", "2020-01-01", "980.00", "800.00", "800.00", "140.00", "10.00", "30.00", "160.00", "0.00", "0.00"),
            ("Paolo Galli", "GLLPLA70A10L219D", "IT4567890D", "VO", "2012-09-01", "1700.00", "1330.00", "1330.00", "310.00", "22.00", "45.00", "266.00", "0.00", "50.00"),
            ("Elena Ricci", "RCCLNE88E41H501G", "IT5678901E", "VO", "2019-11-01", "1100.00", "880.00", "880.00", "190.00", "13.00", "38.00", "176.00", "0.00", "0.00"),
        ];

        for (var i = 0; i < pensioni.Length; i++)
        {
            var p = pensioni[i];
            var campi = new Dictionary<string, string?>
            {
                ["CodiceFiscale"] = p.Cf,
                ["NumeroPensione"] = p.NumeroPensione,
                ["CategoriaPensione"] = p.Categoria,
                ["Decorrenza"] = p.Decorrenza,
                ["ImportoLordoMensile"] = p.Lordo,
                ["NettoMensile"] = p.Netto,
                ["Tredicesima"] = p.Tredicesima,
                ["RitenuteIrpef"] = p.Irpef,
                ["Addizionali"] = p.Addiz,
                ["Detrazioni"] = p.Detr,
                ["QuotaCedibile"] = p.QuotaCed,
                ["QuotaPignorabile"] = p.QuotaPign,
                ["CessioniODelegheInCorso"] = p.Cessioni,
            };

            yield return new DocumentoSpec(
                TipoDocumento.ObisM, "obis-m", "Modello OBIS/M", "INPS — Istituto Nazionale Previdenza Sociale",
                $"Si comunica a {p.Persona} l'importo della pensione erogata nel mese di riferimento, con il dettaglio delle trattenute e della quota cedibile.",
                $"obis-m-{i + 1:00}", Layout[i], p.Persona, campi);

            yield return new DocumentoSpec(
                TipoDocumento.ComunicazioneCedibilitaInps, "comunicazione-cedibilita-inps", "Comunicazione di cedibilità (mod. AP107)", "INPS — Istituto Nazionale Previdenza Sociale",
                $"Attestazione, ai sensi della normativa sulla cessione del quinto, della quota di pensione cedibile per {p.Persona}, CF {p.Cf}.",
                $"comunicazione-cedibilita-inps-{i + 1:00}", Layout[i], p.Persona, campi);
        }
    }

    private static IEnumerable<DocumentoSpec> AllegatoB1()
    {
        (string Persona, string Cf, string Finanziaria, string Finanziamento, string Durata, string Rata,
         string Stato, string Anzianita, string Inquadramento, string Cessioni, string QuotaAttestata, string Validita)[] righe =
        [
            ("Anna Bianchi", "BNCNNA60A41H501N", "Finservice Cessioni SpA", "12000.00", "60", "220.00", "Ruolo", "12 anni", "Area Terza F5", "0.00", "230.00", "60"),
            ("Luca Moretti", "MRTLCU75B15F205O", "Prestito Facile SpA", "15000.00", "84", "200.00", "Ruolo", "8 anni", "Area Seconda F3", "0.00", "260.00", "60"),
            ("Sara Conti", "CNTSRA82D50G273N", "Cedibilia Group SpA", "9000.00", "48", "210.00", "Ruolo", "5 anni", "Area Terza F2", "0.00", "215.00", "60"),
            ("Paolo Galli", "GLLPLA70A10L219D", "Quinto Sereno SpA", "18000.00", "96", "235.00", "Ruolo", "20 anni", "Area Terza F6", "60.00", "300.00", "60"),
            ("Elena Ricci", "RCCLNE88E41H501G", "Nuova Cessione SpA", "10500.00", "60", "195.00", "Ruolo", "6 anni", "Area Seconda F4", "0.00", "200.00", "60"),
        ];

        for (var i = 0; i < righe.Length; i++)
        {
            var r = righe[i];
            var campi = new Dictionary<string, string?>
            {
                ["RagioneSocialeFinanziaria"] = r.Finanziaria,
                ["ImportoFinanziamento"] = r.Finanziamento,
                ["DurataMesi"] = r.Durata,
                ["ImportoRata"] = r.Rata,
                ["CodiceFiscale"] = r.Cf,
                ["StatoGiuridico"] = r.Stato,
                ["Anzianita"] = r.Anzianita,
                ["Inquadramento"] = r.Inquadramento,
                ["CessioniODelegheInCorso"] = r.Cessioni,
                ["QuotaCedibileAttestata"] = r.QuotaAttestata,
                ["ValiditaGiorni"] = r.Validita,
            };

            yield return new DocumentoSpec(
                TipoDocumento.AllegatoB1Noipa, "allegato-b1-noipa", "Allegato B1 — Attestazione quota cedibile (NoiPA)", "NoiPA — Gestione giuridico-economica del personale statale",
                $"Attestazione telematica della quota di stipendio cedibile per {r.Persona}, CF {r.Cf}, ai fini della pratica di cessione del quinto verso {r.Finanziaria}.",
                $"allegato-b1-noipa-{i + 1:00}", Layout[i], r.Persona, campi);
        }
    }

    private static IEnumerable<DocumentoSpec> CertificazioneUnica()
    {
        (string Persona, string Sostituto, string Cf, string RedditoIndet, string RedditoDet, string Giorni,
         string Irpef, string Addiz, string Imponibile, string Contributi, string Tfr, string CategoriaPensione, string RedditoPensione)[] righe =
        [
            ("Anna Bianchi", "INPS0000000000", "BNCNNA60A41H501N", "", "", "365", "2450.00", "180.00", "", "", "", "VO", "12350.00"),
            ("Luca Moretti", "RSSDDD85E15H501K", "MRTLCU75B15F205O", "24500.00", "", "365", "3980.00", "210.00", "24500.00", "2350.00", "1900.00", "", ""),
            ("Sara Conti", "GMMSPA00123450X", "CNTSRA82D50G273N", "", "15800.00", "210", "1890.00", "95.00", "15800.00", "1520.00", "1200.00", "", ""),
            ("Paolo Galli", "ACME000998877X", "GLLPLA70A10L219D", "38200.00", "", "365", "7650.00", "350.00", "38200.00", "3660.00", "2950.00", "", ""),
            ("Elena Ricci", "BETASRL0011223X", "RCCLNE88E41H501G", "16400.00", "", "365", "2010.00", "105.00", "16400.00", "1570.00", "1250.00", "", ""),
        ];

        for (var i = 0; i < righe.Length; i++)
        {
            var r = righe[i];
            string? OpNull(string v) => string.IsNullOrEmpty(v) ? null : v;

            var campi = new Dictionary<string, string?>
            {
                ["CodiceFiscaleSostituto"] = r.Sostituto,
                ["CodiceFiscale"] = r.Cf,
                ["RedditoLavoroDipendenteIndeterminato"] = OpNull(r.RedditoIndet),
                ["RedditoLavoroDipendenteDeterminato"] = OpNull(r.RedditoDet),
                ["GiorniDetrazioni"] = r.Giorni,
                ["RitenuteIrpef"] = r.Irpef,
                ["Addizionali"] = r.Addiz,
                ["ImponibilePrevidenziale"] = OpNull(r.Imponibile),
                ["ContributiPrevidenziali"] = OpNull(r.Contributi),
                ["TfrAltreIndennita"] = OpNull(r.Tfr),
                ["CategoriaPensione"] = OpNull(r.CategoriaPensione),
                ["RedditoPensione"] = OpNull(r.RedditoPensione),
            };

            yield return new DocumentoSpec(
                TipoDocumento.CertificazioneUnica, "certificazione-unica", "Certificazione Unica", "Agenzia delle Entrate — modello CU",
                $"Certificazione dei redditi corrisposti a {r.Persona}, CF {r.Cf}, e delle relative ritenute operate nell'anno d'imposta.",
                $"certificazione-unica-{i + 1:00}", Layout[i], r.Persona, campi);
        }
    }

    private static IEnumerable<DocumentoSpec> Secci()
    {
        (string Persona, string Finanziatore, string? Intermediario, string Oam, string Credito, string Dovuto,
         string Tan, string Taeg, string Rate, string Rata, string Durata, string Decorrenza, string Scadenza,
         string Spese, string Estinzione, string Iban)[] righe =
        [
            ("Anna Bianchi", "Prestito Sereno SpA", "Mediazione Quinto Srl", "A12345", "12000.00", "14400.00", "6.50", "7.20", "60", "240.00", "60", "2026-08-01", "2031-07-31", "150.00", "Nessuna penale", "IT60X0542811101000000123456"),
            ("Luca Moretti", "Finservice Cessioni SpA", null, "B23456", "15000.00", "16800.00", "5.80", "6.40", "84", "200.00", "84", "2026-09-01", "2033-08-31", "120.00", "Penale 1% del residuo", "IT19A0300203280000400162356"),
            ("Sara Conti", "Cedibilia Group SpA", "Rete Broker Italia Srl", "C34567", "9000.00", "10080.00", "6.90", "7.60", "48", "210.00", "48", "2026-10-01", "2030-09-30", "90.00", "Nessuna penale", "IT96C0200812345000012345678"),
            ("Paolo Galli", "Quinto Sereno SpA", "Mediazione Quinto Srl", "D45678", "18000.00", "22560.00", "7.10", "7.90", "96", "235.00", "96", "2026-06-01", "2034-05-31", "180.00", "Penale 0.5% del residuo", "IT49F0303209600010000012345"),
            ("Elena Ricci", "Nuova Cessione SpA", null, "E56789", "10500.00", "11700.00", "5.50", "6.10", "60", "195.00", "60", "2026-07-15", "2031-06-30", "100.00", "Nessuna penale", "IT98T0100503382000000123123"),
        ];

        for (var i = 0; i < righe.Length; i++)
        {
            var r = righe[i];
            var campi = new Dictionary<string, string?>
            {
                ["Finanziatore"] = r.Finanziatore,
                ["Intermediario"] = r.Intermediario,
                ["NumeroIscrizioneOam"] = r.Oam,
                ["ImportoTotaleCredito"] = r.Credito,
                ["ImportoTotaleDovuto"] = r.Dovuto,
                ["Tan"] = r.Tan,
                ["TaegIsc"] = r.Taeg,
                ["NumeroRate"] = r.Rate,
                ["ImportoRata"] = r.Rata,
                ["DurataMesi"] = r.Durata,
                ["Decorrenza"] = r.Decorrenza,
                ["Scadenza"] = r.Scadenza,
                ["Spese"] = r.Spese,
                ["CondizioniEstinzioneAnticipata"] = r.Estinzione,
                ["IbanErogazione"] = r.Iban,
            };

            yield return new DocumentoSpec(
                TipoDocumento.Secci, "secci", "SECCI — Informazioni Europee di Base sul Credito ai Consumatori", r.Finanziatore,
                $"Informativa precontrattuale SECCI relativa al finanziamento contro cessione del quinto per {r.Persona}.",
                $"secci-{i + 1:00}", Layout[i], r.Persona, campi);
        }
    }
}
