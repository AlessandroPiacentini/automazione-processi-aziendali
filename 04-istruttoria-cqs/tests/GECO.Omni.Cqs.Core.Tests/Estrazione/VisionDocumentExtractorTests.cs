using System.Text;
using GECO.Omni.Abstractions;
using GECO.Omni.Cqs;
using GECO.Omni.Cqs.Core;
using GECO.Omni.Cqs.Core.Tests.Fakes;
using GECO.Omni.Cqs.Core.Validazione;
using Xunit;

namespace GECO.Omni.Cqs.Core.Tests;

/// <summary>
/// R4 (§4.2, gap G1): percorso immagine di <see cref="IDocumentExtractor"/>. Stesso schema/stessa
/// confidence composita di <see cref="SchemaGuidedDocumentExtractor"/> (via <c>ConfidenzaComposita</c>,
/// condivisa) ma niente <see cref="GECO.Omni.Memory.IDocumentParser"/> — l'immagine va al modello
/// come contenuto, non come testo pre-parsato.
/// </summary>
public class VisionDocumentExtractorTests
{
    // Byte fittizi, non decodificabili come immagine reale: questi test esercitano il resto della
    // pipeline (prompt, provenienza, confidence composita), non il gate di qualità (R4 punto 2,
    // vedi QualitaImmagineTests in Cqs.Core.Tests/Validazione) — disabilitato esplicitamente.
    private static readonly ExtractionOptions OpzioniSenzaGateQualita = new() { QualitaImmagine = new QualitaImmagineOptions { Abilitato = false } };

    private static Stream ImmagineFittizia() => new MemoryStream([1, 2, 3, 4]); // bytes qualsiasi: il fake non decodifica davvero l'immagine

    [Fact]
    public async Task Estrazione_da_immagine_valorizza_sempre_la_provenienza()
    {
        var rispostaLlm = new EstrazioneCampiResponse(
        [
            new CampoEstrattoLlm("CodiceFiscale", "RSSMRA80A01H501U", 0.9, null),
            new CampoEstrattoLlm("NettoMensile", "1600.00", 0.85, null),
        ]);

        var extractor = new VisionDocumentExtractor(new FakeAiResponsesClient(rispostaLlm), OpzioniSenzaGateQualita);

        var campi = await extractor.EstraiCampiAsync(ImmagineFittizia(), TipoDocumento.BustaPaga, "doc-foto-1", "busta.jpg");

        Assert.NotEmpty(campi);
        Assert.All(campi, c => Assert.Equal("doc-foto-1", c.DocumentoFonteId));
    }

    [Fact]
    public async Task Messaggio_inviato_al_modello_contiene_limmagine_in_base64_con_media_type_corretto()
    {
        var client = new FakeAiResponsesClient(new EstrazioneCampiResponse([new CampoEstrattoLlm("CodiceFiscale", null, 0.0, null)]));
        var extractor = new VisionDocumentExtractor(client, OpzioniSenzaGateQualita);

        var bytesImmagine = new byte[] { 10, 20, 30 };
        await extractor.EstraiCampiAsync(new MemoryStream(bytesImmagine), TipoDocumento.ObisM, "doc-foto-2", "cedolino.png");

        Assert.NotNull(client.UltimeOpzioni);
        var parteImmagine = client.UltimeOpzioni!.Messages!.Single().ContentParts!.Single(p => p.Kind == AiContentPartKind.Image);
        Assert.Equal("image/png", parteImmagine.ImageMediaType);
        Assert.Equal(Convert.ToBase64String(bytesImmagine), parteImmagine.ImageBase64);
    }

    [Fact]
    public async Task Prompt_include_lo_schema_del_tipo_di_documento_richiesto()
    {
        var client = new FakeAiResponsesClient(new EstrazioneCampiResponse([new CampoEstrattoLlm("Finanziatore", null, 0.0, null)]));
        var extractor = new VisionDocumentExtractor(client, OpzioniSenzaGateQualita);

        await extractor.EstraiCampiAsync(ImmagineFittizia(), TipoDocumento.Secci, "doc-foto-3", "secci.jpg");

        Assert.NotNull(client.UltimoPrompt);
        Assert.Contains("ImportoTotaleCredito", client.UltimoPrompt);
    }

    [Fact]
    public async Task Codice_fiscale_con_checksum_errato_e_marcato_da_verificare_anche_dal_percorso_immagine()
    {
        var rispostaLlm = new EstrazioneCampiResponse([new CampoEstrattoLlm("CodiceFiscale", "RSSMRA80A01H501X", 0.97, null)]);
        var extractor = new VisionDocumentExtractor(new FakeAiResponsesClient(rispostaLlm), OpzioniSenzaGateQualita);

        var campi = await extractor.EstraiCampiAsync(ImmagineFittizia(), TipoDocumento.BustaPaga, "doc-foto-4", "busta.jpg");

        var cf = campi.Single(c => c.Nome == "CodiceFiscale");
        Assert.True(cf.Confidence <= 0.2);
        Assert.Contains("Formato non valido", cf.Nota);
    }

    /// <summary>R4 punto 2 (§4.4): un'immagine sotto soglia di qualità non deve nemmeno raggiungere il modello — rifiutata prima, non estratta silenziosamente male.</summary>
    [Fact]
    public async Task Immagine_sotto_soglia_di_qualita_viene_rifiutata_senza_chiamare_il_modello()
    {
        var client = new FakeAiResponsesClient(new EstrazioneCampiResponse([new CampoEstrattoLlm("CodiceFiscale", "RSSMRA80A01H501U", 0.9, null)]));
        var extractor = new VisionDocumentExtractor(client); // gate di default attivo, nessuna opzione permissiva

        var eccezione = await Assert.ThrowsAsync<DocumentoIlleggibileException>(() =>
            extractor.EstraiCampiAsync(ImmagineFittizia(), TipoDocumento.BustaPaga, "doc-foto-bassa-qualita", "busta.jpg"));

        Assert.Contains("qualità insufficiente", eccezione.Message);
        Assert.Null(client.UltimeOpzioni);
    }

    [Fact]
    public async Task Immagine_vuota_lancia_documento_illeggibile()
    {
        var extractor = new VisionDocumentExtractor(new FakeAiResponsesClient(new EstrazioneCampiResponse([])));

        var eccezione = await Assert.ThrowsAsync<DocumentoIlleggibileException>(() =>
            extractor.EstraiCampiAsync(new MemoryStream(), TipoDocumento.BustaPaga, "doc-foto-vuota", "busta.jpg"));

        Assert.Equal("doc-foto-vuota", eccezione.DocumentoFonteId);
    }

    [Fact]
    public async Task Risposta_senza_campi_lancia_documento_illeggibile()
    {
        var extractor = new VisionDocumentExtractor(new FakeAiResponsesClient(new EstrazioneCampiResponse([])));

        await Assert.ThrowsAsync<DocumentoIlleggibileException>(() =>
            extractor.EstraiCampiAsync(ImmagineFittizia(), TipoDocumento.BustaPaga, "doc-foto-5", "busta.jpg"));
    }
}
