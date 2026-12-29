using System.Text;
using GECO.Omni.Cqs;
using GECO.Omni.Cqs.Core;
using GECO.Omni.Cqs.Core.Tests.Fakes;
using Xunit;

namespace GECO.Omni.Cqs.Core.Tests;

public class DocumentTypeClassifierTests
{
    private static Stream TestoComeStream(string testo) => new MemoryStream(Encoding.UTF8.GetBytes(testo));

    /// <summary>Costruisce un'immagine JPEG minima ma non vuota — basta a superare il controllo "bytes.Length == 0", il resto del percorso immagine non dipende dal contenuto reale del pixel in questo fake.</summary>
    private static Stream ImmagineFinta() => new MemoryStream([0xFF, 0xD8, 0xFF, 0xD9]);

    [Theory]
    [InlineData("ObisM.pdf", TipoDocumento.ObisM)]
    [InlineData("CertificazioneUnica.pdf", TipoDocumento.CertificazioneUnica)]
    [InlineData("DocumentoIdentita.pdf", TipoDocumento.DocumentoIdentita)]
    public async Task Nome_file_che_coincide_con_lenum_classifica_senza_chiamare_lai(string nomeFile, TipoDocumento atteso)
    {
        var client = new FakeAiResponsesClient(new ClassificazioneLlmResponse(null, 0, null));
        var classifier = new DocumentTypeClassifier(new FakePlainTextDocumentParser(), client);

        var esito = await classifier.ClassificaAsync(TestoComeStream("contenuto irrilevante"), nomeFile);

        Assert.Equal(atteso, esito.Tipo);
        Assert.Equal("nome file", esito.Metodo);
        Assert.Equal(1.0, esito.Confidence);
        Assert.Null(client.UltimoPrompt); // l'euristica dal nome non chiama mai l'AI
    }

    [Theory]
    [InlineData("ObisM.foto.jpg")]  // variante degradata del corpus (foto smartphone)
    [InlineData("ObisM.scan.jpg")]  // variante degradata del corpus (scansione)
    [InlineData("obis-m.pdf")]      // separatore diverso
    [InlineData("obis_m.PDF")]      // maiuscole/minuscole ed estensione diversa
    public async Task Euristica_normalizza_suffissi_di_variante_e_separatori(string nomeFile)
    {
        var client = new FakeAiResponsesClient(new ClassificazioneLlmResponse(null, 0, null));
        var classifier = new DocumentTypeClassifier(new FakePlainTextDocumentParser(), client);

        var esito = await classifier.ClassificaAsync(TestoComeStream("irrilevante"), nomeFile);

        Assert.Equal(TipoDocumento.ObisM, esito.Tipo);
        Assert.Equal("nome file", esito.Metodo);
    }

    [Fact]
    public async Task Nome_file_non_corrispondente_ricade_sul_contenuto_testo()
    {
        var rispostaLlm = new ClassificazioneLlmResponse(nameof(TipoDocumento.ObisM), 0.85, "intestazione OBIS/M");
        var client = new FakeAiResponsesClient(rispostaLlm);
        var classifier = new DocumentTypeClassifier(new FakePlainTextDocumentParser(), client);

        var esito = await classifier.ClassificaAsync(TestoComeStream("INPS - OBIS/M - Pensionato Anna Bianchi"), "documento-generico.pdf");

        Assert.Equal(TipoDocumento.ObisM, esito.Tipo);
        Assert.Equal("contenuto", esito.Metodo);
        Assert.Equal(0.85, esito.Confidence);
        Assert.NotNull(client.UltimoPrompt);
        Assert.Contains("documento-generico.pdf", client.UltimoPrompt);
        // Il catalogo di disambiguazione deve comparire nel prompt (i tre gruppi a schema condiviso
        // non sono distinguibili dai soli campi — vedi il commento XML della classe).
        Assert.Contains("OBIS/M", client.UltimoPrompt);
    }

    [Fact]
    public async Task Nome_file_non_corrispondente_su_immagine_ricade_sul_contenuto_immagine()
    {
        var rispostaLlm = new ClassificazioneLlmResponse(nameof(TipoDocumento.DocumentoIdentita), 0.7, null);
        var client = new FakeAiResponsesClient(rispostaLlm);
        var classifier = new DocumentTypeClassifier(new FakePlainTextDocumentParser(), client);

        var esito = await classifier.ClassificaAsync(ImmagineFinta(), "img-1234.jpg");

        Assert.Equal(TipoDocumento.DocumentoIdentita, esito.Tipo);
        Assert.Equal("contenuto", esito.Metodo);
        Assert.NotNull(client.UltimeOpzioni);
        Assert.NotEmpty(client.UltimeOpzioni!.Messages ?? []);
    }

    [Fact]
    public async Task Risposta_ai_senza_tipo_valido_produce_non_riconosciuto()
    {
        var rispostaLlm = new ClassificazioneLlmResponse("QualcosaCheNonEsisteNellEnum", 0.9, null);
        var client = new FakeAiResponsesClient(rispostaLlm);
        var classifier = new DocumentTypeClassifier(new FakePlainTextDocumentParser(), client);

        var esito = await classifier.ClassificaAsync(TestoComeStream("testo qualunque"), "documento-generico.pdf");

        Assert.Null(esito.Tipo);
        Assert.Equal(0, esito.Confidence);
        Assert.Equal("contenuto", esito.Metodo);
    }

    [Fact]
    public async Task Testo_vuoto_dopo_il_parsing_degrada_a_non_riconosciuto_senza_lanciare()
    {
        // A differenza degli estrattori (fail-loud, DocumentoIlleggibileException), il classificatore
        // è deliberatamente permissivo: gira in anteprima, prima che l'utente confermi.
        var client = new FakeAiResponsesClient(new ClassificazioneLlmResponse(nameof(TipoDocumento.ObisM), 0.9, null));
        var classifier = new DocumentTypeClassifier(new FakePlainTextDocumentParser(), client);

        var esito = await classifier.ClassificaAsync(TestoComeStream(""), "documento-generico.pdf");

        Assert.Null(esito.Tipo);
        Assert.Equal("contenuto", esito.Metodo);
        Assert.Null(client.UltimoPrompt); // non arriva nemmeno a chiamare l'AI: testo vuoto, niente da classificare
    }

    [Theory]
    [InlineData(TipoDocumento.ObisM, Platea.PensionatoInps)]
    [InlineData(TipoDocumento.CedolinoPensione, Platea.PensionatoInps)]
    [InlineData(TipoDocumento.ComunicazioneCedibilitaInps, Platea.PensionatoInps)]
    [InlineData(TipoDocumento.AllegatoB1Noipa, Platea.DipendentePubblicoNoiPA)]
    [InlineData(TipoDocumento.BustaPaga, Platea.DipendentePrivato)]
    [InlineData(TipoDocumento.CertificatoStipendioQuotaCedibile, Platea.DipendentePrivato)]
    public void Deduci_platea_da_un_singolo_tipo_ancora(TipoDocumento tipo, Platea attesa)
    {
        Assert.Equal(attesa, PlateaInferenza.Deduci([tipo]));
    }

    [Fact]
    public void Deduci_platea_senza_segnali_riconosciuti_ricade_su_privato()
    {
        Assert.Equal(Platea.DipendentePrivato, PlateaInferenza.Deduci([]));
        Assert.Equal(Platea.DipendentePrivato, PlateaInferenza.Deduci([TipoDocumento.DocumentoIdentita, TipoDocumento.EstrattoConto]));
    }

    [Fact]
    public void Deduci_platea_da_dati_misti_da_priorita_al_segnale_pensionato()
    {
        // Un OBIS/M insieme ad altri documenti generici resta un segnale inequivocabile di platea
        // pensionato — nessun altro tipo "ancora" può comparire nella stessa pratica per costruzione.
        Assert.Equal(Platea.PensionatoInps, PlateaInferenza.Deduci([TipoDocumento.DocumentoIdentita, TipoDocumento.ObisM, TipoDocumento.EstrattoConto]));
    }
}
