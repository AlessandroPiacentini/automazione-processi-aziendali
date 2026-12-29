using System.Text;
using GECO.Omni.Cqs;
using GECO.Omni.Cqs.Core;
using GECO.Omni.Cqs.Core.Tests.Fakes;
using GECO.Omni.Memory.Documents.Parsers;
using QuestPDF.Fluent;
using Xunit;

namespace GECO.Omni.Cqs.Core.Tests;

public class SchemaGuidedDocumentExtractorTests
{
    static SchemaGuidedDocumentExtractorTests() =>
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;

    private static Stream TestoComeStream(string testo) => new MemoryStream(Encoding.UTF8.GetBytes(testo));

    /// <summary>Genera un PDF nativo reale (text-layer vero, via QuestPDF) — non un file di testo rinominato.</summary>
    private static Stream PdfComeStream(string testo)
    {
        var bytes = QuestPDF.Fluent.Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Content().Column(col =>
                {
                    foreach (var riga in testo.Split('\n'))
                        col.Item().Text(riga);
                });
            });
        }).GeneratePdf();
        return new MemoryStream(bytes);
    }

    [Fact]
    public async Task Estrazione_busta_paga_valorizza_sempre_la_provenienza()
    {
        const string testoBustaPagaFittizia = """
            ACME SRL - Busta Paga
            Dipendente: Mario Rossi - CF RSSMRA80A01H501U
            Periodo: Marzo 2026
            Netto in busta: 1.600,00
            TFR maturato: 3.000,00
            """;

        var rispostaLlm = new EstrazioneCampiResponse(
        [
            new CampoEstrattoLlm("CodiceFiscale", "RSSMRA80A01H501U", 0.98, null),
            new CampoEstrattoLlm("NettoMensile", "1600.00", 0.95, null),
            new CampoEstrattoLlm("TfrMaturato", "3000.00", 0.92, null),
            new CampoEstrattoLlm("Qualifica", "Impiegato", 0.4, "Voce non chiaramente etichettata nel layout."),
            new CampoEstrattoLlm("CessioniODelegheInCorso", null, 0.0, null),
        ]);

        var extractor = new SchemaGuidedDocumentExtractor(
            new FakePlainTextDocumentParser(),
            new FakeAiResponsesClient(rispostaLlm));

        var campi = await extractor.EstraiCampiAsync(
            TestoComeStream(testoBustaPagaFittizia), TipoDocumento.BustaPaga, "doc-busta-1");

        Assert.NotEmpty(campi);
        Assert.All(campi, c => Assert.Equal("doc-busta-1", c.DocumentoFonteId));
    }

    [Fact]
    public async Task Campo_sotto_soglia_di_confidence_e_marcato_da_verificare()
    {
        var rispostaLlm = new EstrazioneCampiResponse(
        [
            new CampoEstrattoLlm("NettoMensile", "1600.00", 0.95, null),
            new CampoEstrattoLlm("Qualifica", "Impiegato", 0.4, null),
        ]);

        var extractor = new SchemaGuidedDocumentExtractor(
            new FakePlainTextDocumentParser(),
            new FakeAiResponsesClient(rispostaLlm),
            new ExtractionOptions { MinFieldConfidence = 0.7 });

        var campi = await extractor.EstraiCampiAsync(TestoComeStream("busta paga"), TipoDocumento.BustaPaga, "doc-busta-2");

        var nettoMensile = campi.Single(c => c.Nome == "NettoMensile");
        var qualifica = campi.Single(c => c.Nome == "Qualifica");

        Assert.Null(nettoMensile.Nota);
        Assert.NotNull(qualifica.Nota);
        Assert.Contains("Da verificare", qualifica.Nota);
    }

    [Fact]
    public async Task Estrazione_obis_m_valorizza_sempre_la_provenienza()
    {
        const string testoObisMFittizio = """
            INPS - OBIS/M
            Pensionato: Anna Bianchi - CF BNCNNA55A41H501Q
            Categoria pensione: VO
            Importo netto mensile: 950,00
            Quota cedibile: 190,00
            """;

        var rispostaLlm = new EstrazioneCampiResponse(
        [
            new CampoEstrattoLlm("CodiceFiscale", "BNCNNA55A41H501Q", 0.99, null),
            new CampoEstrattoLlm("NettoMensile", "950.00", 0.97, null),
            new CampoEstrattoLlm("QuotaCedibile", "190.00", 0.96, null),
            new CampoEstrattoLlm("CategoriaPensione", "VO", 0.9, null),
        ]);

        var extractor = new SchemaGuidedDocumentExtractor(
            new FakePlainTextDocumentParser(),
            new FakeAiResponsesClient(rispostaLlm));

        var campi = await extractor.EstraiCampiAsync(
            TestoComeStream(testoObisMFittizio), TipoDocumento.ObisM, "doc-obism-1");

        Assert.NotEmpty(campi);
        Assert.All(campi, c => Assert.Equal("doc-obism-1", c.DocumentoFonteId));
        Assert.Equal("950.00", campi.Single(c => c.Nome == "NettoMensile").Valore);
    }

    [Fact]
    public async Task Prompt_include_lo_schema_del_tipo_di_documento_richiesto()
    {
        // Almeno un campo (anche null): un array vuoto ora lancia DocumentoIlleggibileException
        // (R4, G5) — non è più un modo valido di simulare "nessun dato", vedi i test dedicati sotto.
        var rispostaLlm = new EstrazioneCampiResponse([new CampoEstrattoLlm("CodiceFiscaleSostituto", null, 0.0, null)]);
        var client = new FakeAiResponsesClient(rispostaLlm);
        var extractor = new SchemaGuidedDocumentExtractor(new FakePlainTextDocumentParser(), client);

        await extractor.EstraiCampiAsync(TestoComeStream("qualsiasi testo"), TipoDocumento.CertificazioneUnica, "doc-cu-1");

        Assert.NotNull(client.UltimoPrompt);
        Assert.Contains("RedditoLavoroDipendenteIndeterminato", client.UltimoPrompt);
    }

    /// <summary>R4, gap G5 (§4.4): testo vuoto dopo il parsing (es. una scansione senza OCR) è un errore esplicito, non un "nessun campo trovato" silenzioso — non si arriva nemmeno a chiamare l'LLM.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Testo_vuoto_dopo_il_parsing_lancia_documento_illeggibile(string testoVuoto)
    {
        var client = new FakeAiResponsesClient(new EstrazioneCampiResponse([]));
        var extractor = new SchemaGuidedDocumentExtractor(new FakePlainTextDocumentParser(), client);

        var eccezione = await Assert.ThrowsAsync<DocumentoIlleggibileException>(() =>
            extractor.EstraiCampiAsync(TestoComeStream(testoVuoto), TipoDocumento.BustaPaga, "doc-vuoto"));

        Assert.Equal("doc-vuoto", eccezione.DocumentoFonteId);
        Assert.Null(client.UltimoPrompt); // non deve nemmeno arrivare a chiamare l'LLM
    }

    /// <summary>R4, gap G5: anche con testo non vuoto, un array di campi completamente vuoto dal modello viola il contratto del prompt — è un'estrazione fallita, non "nessun dato".</summary>
    [Fact]
    public async Task Risposta_llm_senza_campi_lancia_documento_illeggibile()
    {
        var extractor = new SchemaGuidedDocumentExtractor(
            new FakePlainTextDocumentParser(),
            new FakeAiResponsesClient(new EstrazioneCampiResponse([])));

        var eccezione = await Assert.ThrowsAsync<DocumentoIlleggibileException>(() =>
            extractor.EstraiCampiAsync(TestoComeStream("testo non vuoto ma il modello non risponde con campi"), TipoDocumento.BustaPaga, "doc-risposta-vuota"));

        Assert.Equal("doc-risposta-vuota", eccezione.DocumentoFonteId);
    }

    /// <summary>
    /// Gap G2: senza <c>nomeFile</c>,
    /// <see cref="CompositeDocumentParser"/> non può indovinare il MIME e ripiega sempre sul primo
    /// parser registrato. Qui il primo registrato è <see cref="PlainTextDocumentParser"/> (come in
    /// produzione, vedi <c>Program.cs</c>) — se il fix non funzionasse, un PDF nativo verrebbe letto
    /// come byte grezzi decodificati UTF-8: il prompt conterrebbe l'header binario <c>%PDF</c> invece
    /// del testo vero, e il campo atteso non comparirebbe mai. Con <c>nomeFile</c> passato a valle,
    /// il composite instrada correttamente a <see cref="PdfDocumentParser"/> (via PdfPig) e il prompt
    /// contiene il testo layer reale.
    /// </summary>
    [Fact]
    public async Task Pdf_nativo_usa_il_parser_pdf_non_il_plaintext_su_byte_grezzi()
    {
        const string testoBustaPagaPdf = """
            ACME SRL - Busta Paga
            Dipendente: Mario Rossi - CF RSSMRA80A01H501U
            Netto in busta: 1.750,00
            TFR maturato: 4.200,00
            """;

        var compositeParser = new CompositeDocumentParser(
        [
            new PlainTextDocumentParser(), // primo registrato: bersaglio del fallback se G2 regredisce
            new PdfDocumentParser(),
        ]);

        var rispostaLlm = new EstrazioneCampiResponse(
        [
            new CampoEstrattoLlm("NettoMensile", "1750.00", 0.95, null),
        ]);
        var client = new FakeAiResponsesClient(rispostaLlm);

        var extractor = new SchemaGuidedDocumentExtractor(compositeParser, client);

        var campi = await extractor.EstraiCampiAsync(
            PdfComeStream(testoBustaPagaPdf), TipoDocumento.BustaPaga, "doc-busta-pdf-1", nomeFile: "busta.pdf");

        Assert.NotNull(client.UltimoPrompt);
        Assert.DoesNotContain("%PDF", client.UltimoPrompt);
        Assert.Contains("1.750,00", client.UltimoPrompt);
        Assert.Contains("Mario Rossi", client.UltimoPrompt);

        Assert.Equal("1750.00", campi.Single(c => c.Nome == "NettoMensile").Valore);
    }

    /// <summary>
    /// R3 (§4.3, gap G3): la confidence auto-dichiarata dall'LLM da sola non è affidabile — un
    /// campo che fallisce <see cref="GECO.Omni.Cqs.Core.Validazione.FieldFormatValidator"/> (qui: un
    /// checksum CF errato) ha la confidence forzata bassa e viene marcato «da verificare» anche se
    /// l'LLM si dichiara sicurissimo (0.98). Il numero grezzo dell'LLM non basta più da solo.
    /// </summary>
    [Fact]
    public async Task Codice_fiscale_con_checksum_errato_e_marcato_da_verificare_anche_con_alta_confidence_llm()
    {
        var rispostaLlm = new EstrazioneCampiResponse(
        [
            new CampoEstrattoLlm("CodiceFiscale", "RSSMRA80A01H501X", 0.98, null), // checksum errato: atteso 'U'
            new CampoEstrattoLlm("NettoMensile", "1600.00", 0.95, null),
        ]);

        var extractor = new SchemaGuidedDocumentExtractor(
            new FakePlainTextDocumentParser(),
            new FakeAiResponsesClient(rispostaLlm));

        var campi = await extractor.EstraiCampiAsync(
            TestoComeStream("busta paga fittizia"), TipoDocumento.BustaPaga, "doc-busta-checksum");

        var cf = campi.Single(c => c.Nome == "CodiceFiscale");
        Assert.True(cf.Confidence <= 0.2, $"Confidence composita attesa <= 0.2, trovata {cf.Confidence}.");
        Assert.NotNull(cf.Nota);
        Assert.Contains("Da verificare", cf.Nota);
        Assert.Contains("Formato non valido", cf.Nota);
        Assert.Contains("carattere di controllo", cf.Nota);

        // Il campo con formato valido non viene toccato dalla passata di validazione.
        var netto = campi.Single(c => c.Nome == "NettoMensile");
        Assert.Equal(0.95, netto.Confidence);
        Assert.Null(netto.Nota);
    }

    [Fact]
    public async Task Iban_con_checksum_errato_e_marcato_da_verificare()
    {
        var rispostaLlm = new EstrazioneCampiResponse(
        [
            new CampoEstrattoLlm("Finanziatore", "Prestito Sereno SpA", 0.9, null),
            new CampoEstrattoLlm("IbanErogazione", "IT61X0542811101000000123456", 0.97, null), // checksum errato
        ]);

        var extractor = new SchemaGuidedDocumentExtractor(
            new FakePlainTextDocumentParser(),
            new FakeAiResponsesClient(rispostaLlm));

        var campi = await extractor.EstraiCampiAsync(
            TestoComeStream("SECCI fittizio"), TipoDocumento.Secci, "doc-secci-iban");

        var iban = campi.Single(c => c.Nome == "IbanErogazione");
        Assert.True(iban.Confidence <= 0.2);
        Assert.Contains("checksum IBAN", iban.Nota);
    }
}
