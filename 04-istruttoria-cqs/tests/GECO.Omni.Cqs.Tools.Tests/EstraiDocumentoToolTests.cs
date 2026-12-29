using GECO.Omni.Abstractions;
using GECO.Omni.Cqs;
using GECO.Omni.Cqs.Tools.Tests.Fakes;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace GECO.Omni.Cqs.Tools.Tests;

public class EstraiDocumentoToolTests
{
    private static AiToolCall ToolCall(string argumentsJson) => new()
    {
        FunctionName = EstraiDocumentoTool.Name,
        CallId = "call-1",
        ArgumentsJson = argumentsJson,
    };

    private static Pratica PraticaConDocumento(string documentoId, TipoDocumento tipo) => new(
        "pratica-1", "tenant-1", Platea.DipendentePrivato,
        [new DocumentoPratica(documentoId, tipo, "busta.pdf", "pdf", [])]);

    [Fact]
    public async Task Estrazione_riuscita_aggiorna_i_campi_e_salva_la_pratica()
    {
        var praticaStore = new FakePraticaStore();
        praticaStore.Seed(PraticaConDocumento("doc-1", TipoDocumento.BustaPaga));
        praticaStore.SeedDocumento("tenant-1", "doc-1", "busta paga di test"u8.ToArray());

        var campi = new[] { new CampoEstratto("NettoMensile", "1600.00", 0.95, "doc-1") };
        var extractor = new FakeDocumentExtractor(campi);

        var tool = new EstraiDocumentoTool(
            new FakeAgenticContextProvider("tenant-1"), NullLogger<EstraiDocumentoTool>.Instance,
            praticaStore, extractor);

        var risultato = await tool.ExecuteAsync(ToolCall("""{"pratica_id":"pratica-1","documento_id":"doc-1"}"""));

        Assert.NotEqual(ToolCallValidationStatus.Blocked, risultato.LogEntry.ValidationStatus);
        Assert.Contains("NettoMensile", risultato.OutputJson);
        Assert.Equal(TipoDocumento.BustaPaga, extractor.UltimoTipo);
        Assert.Equal("doc-1", extractor.UltimoDocumentoFonteId);

        var praticaSalvata = praticaStore.UltimaPraticaSalvata;
        Assert.NotNull(praticaSalvata);
        Assert.Single(praticaSalvata!.Documenti.Single().Campi);
    }

    /// <summary>FASE 10: un campo a bassa confidence richiede sospensione del run (PuntoHil.CampoBassaConfidence).</summary>
    [Fact]
    public async Task Campo_a_bassa_confidence_richiede_sospensione_del_run()
    {
        var praticaStore = new FakePraticaStore();
        praticaStore.Seed(PraticaConDocumento("doc-1", TipoDocumento.BustaPaga));
        praticaStore.SeedDocumento("tenant-1", "doc-1", "busta paga di test"u8.ToArray());

        var campi = new[] { new CampoEstratto("NettoMensile", "1600.00", 0.4, "doc-1", Nota: "Da verificare: confidence sotto soglia.") };
        var extractor = new FakeDocumentExtractor(campi);

        var tool = new EstraiDocumentoTool(
            new FakeAgenticContextProvider("tenant-1"), NullLogger<EstraiDocumentoTool>.Instance,
            praticaStore, extractor);

        var risultato = await tool.ExecuteAsync(ToolCall("""{"pratica_id":"pratica-1","documento_id":"doc-1"}"""));

        Assert.True(risultato.RequestsSuspension);
    }

    [Fact]
    public async Task Campi_confidence_alta_non_richiedono_sospensione_del_run()
    {
        var praticaStore = new FakePraticaStore();
        praticaStore.Seed(PraticaConDocumento("doc-1", TipoDocumento.BustaPaga));
        praticaStore.SeedDocumento("tenant-1", "doc-1", "busta paga di test"u8.ToArray());

        // TfrMaturato non è tra i campi critici senza checksum (R4 punto 2): un campo critico
        // (es. NettoMensile) in un solo documento verrebbe ora marcato fonte-unica a prescindere
        // dalla confidence — vedi Campo_critico_fonte_unica_*.
        var campi = new[] { new CampoEstratto("TfrMaturato", "1600.00", 0.95, "doc-1") };
        var extractor = new FakeDocumentExtractor(campi);

        var tool = new EstraiDocumentoTool(
            new FakeAgenticContextProvider("tenant-1"), NullLogger<EstraiDocumentoTool>.Instance,
            praticaStore, extractor);

        var risultato = await tool.ExecuteAsync(ToolCall("""{"pratica_id":"pratica-1","documento_id":"doc-1"}"""));

        Assert.False(risultato.RequestsSuspension);
    }

    [Fact]
    public async Task Estrazione_riuscita_registra_ogni_campo_nell_audit_trail_della_pratica()
    {
        var praticaStore = new FakePraticaStore();
        praticaStore.Seed(PraticaConDocumento("doc-1", TipoDocumento.BustaPaga));
        praticaStore.SeedDocumento("tenant-1", "doc-1", "busta paga di test"u8.ToArray());

        var campi = new[]
        {
            new CampoEstratto("NettoMensile", "1600.00", 0.95, "doc-1"),
            new CampoEstratto("TfrMaturato", "1800.00", 0.9, "doc-1"),
        };
        var extractor = new FakeDocumentExtractor(campi);
        var auditTrail = new FakeCqsAuditTrail();

        var tool = new EstraiDocumentoTool(
            new FakeAgenticContextProvider("tenant-1"), NullLogger<EstraiDocumentoTool>.Instance,
            praticaStore, extractor, auditTrail);

        await tool.ExecuteAsync(ToolCall("""{"pratica_id":"pratica-1","documento_id":"doc-1"}"""));

        Assert.Single(auditTrail.ChiamateTool);
        Assert.Equal(2, auditTrail.Estrazioni.Count);
        Assert.All(auditTrail.Estrazioni, e => Assert.Equal("pratica-1", e.PraticaId));
        Assert.Contains(auditTrail.Estrazioni, e => e.Campo.Nome == "NettoMensile");
        Assert.Contains(auditTrail.Estrazioni, e => e.Campo.Nome == "TfrMaturato");
    }

    [Fact]
    public async Task Pratica_inesistente_restituisce_errore()
    {
        var tool = new EstraiDocumentoTool(
            new FakeAgenticContextProvider("tenant-1"), NullLogger<EstraiDocumentoTool>.Instance,
            new FakePraticaStore(), new FakeDocumentExtractor([]));

        var risultato = await tool.ExecuteAsync(ToolCall("""{"pratica_id":"non-esiste","documento_id":"doc-1"}"""));

        Assert.Equal(ToolCallValidationStatus.Blocked, risultato.LogEntry.ValidationStatus);
    }

    [Fact]
    public async Task Documento_non_presente_nella_pratica_restituisce_errore()
    {
        var praticaStore = new FakePraticaStore();
        praticaStore.Seed(PraticaConDocumento("doc-1", TipoDocumento.BustaPaga));

        var tool = new EstraiDocumentoTool(
            new FakeAgenticContextProvider("tenant-1"), NullLogger<EstraiDocumentoTool>.Instance,
            praticaStore, new FakeDocumentExtractor([]));

        var risultato = await tool.ExecuteAsync(ToolCall("""{"pratica_id":"pratica-1","documento_id":"non-esiste"}"""));

        Assert.Equal(ToolCallValidationStatus.Blocked, risultato.LogEntry.ValidationStatus);
    }

    /// <summary>R4, gap G5 (§4.4): un documento illeggibile è un fallimento esplicito — errore al chiamante E audit trail, non solo un log.</summary>
    [Fact]
    public async Task Documento_illeggibile_restituisce_errore_e_finisce_nell_audit_trail()
    {
        var praticaStore = new FakePraticaStore();
        praticaStore.Seed(PraticaConDocumento("doc-1", TipoDocumento.BustaPaga));
        praticaStore.SeedDocumento("tenant-1", "doc-1", []);

        var eccezione = new DocumentoIlleggibileException("doc-1", "il testo estratto è vuoto.");
        var extractor = new FakeDocumentExtractor([], eccezione);
        var auditTrail = new FakeCqsAuditTrail();

        var tool = new EstraiDocumentoTool(
            new FakeAgenticContextProvider("tenant-1"), NullLogger<EstraiDocumentoTool>.Instance,
            praticaStore, extractor, auditTrail);

        var risultato = await tool.ExecuteAsync(ToolCall("""{"pratica_id":"pratica-1","documento_id":"doc-1"}"""));

        Assert.Equal(ToolCallValidationStatus.Blocked, risultato.LogEntry.ValidationStatus);
        Assert.Contains("illeggibile", risultato.OutputJson, StringComparison.OrdinalIgnoreCase);

        Assert.Single(auditTrail.ChiamateTool);
        Assert.Contains("Illeggibile", auditTrail.ChiamateTool.Single().Esito);
    }

    /// <summary>
    /// R3 punto 3 (§4.3): nessun checksum esiste per un importo "plausibile ma sbagliato" (a
    /// differenza di CF/IBAN) — solo il disaccordo con un altro documento della stessa pratica può
    /// intercettarlo. Simula un fascicolo dove la Certificazione Unica è già stata estratta con
    /// NettoMensile 1750,00 e la busta paga, estratta ora, legge lo stesso campo come 1150,00 (un
    /// errore di lettura "plausibile" — non malformato, quindi la sola validazione di formato lo
    /// lascerebbe passare). Entrambi i documenti devono finire marcati "Da verificare".
    /// </summary>
    [Fact]
    public async Task Netto_discordante_tra_cu_e_busta_paga_marca_entrambi_i_documenti_e_richiede_sospensione()
    {
        var praticaStore = new FakePraticaStore();
        var pratica = new Pratica("pratica-1", "tenant-1", Platea.DipendentePrivato,
        [
            new DocumentoPratica("doc-cu", TipoDocumento.CertificazioneUnica, "cu.pdf", "pdf",
                [new CampoEstratto("NettoMensile", "1750.00", 0.95, "doc-cu")]), // già estratta in una chiamata precedente
            new DocumentoPratica("doc-busta", TipoDocumento.BustaPaga, "busta.pdf", "pdf", []),
        ]);
        praticaStore.Seed(pratica);
        praticaStore.SeedDocumento("tenant-1", "doc-busta", "busta paga di test"u8.ToArray());

        var campiBusta = new[] { new CampoEstratto("NettoMensile", "1150.00", 0.95, "doc-busta") };
        var extractor = new FakeDocumentExtractor(campiBusta);
        var auditTrail = new FakeCqsAuditTrail();

        var tool = new EstraiDocumentoTool(
            new FakeAgenticContextProvider("tenant-1"), NullLogger<EstraiDocumentoTool>.Instance,
            praticaStore, extractor, auditTrail);

        var risultato = await tool.ExecuteAsync(ToolCall("""{"pratica_id":"pratica-1","documento_id":"doc-busta"}"""));

        Assert.True(risultato.RequestsSuspension, "Il disaccordo cross-documento deve richiedere sospensione, non passare in silenzio.");

        var praticaSalvata = praticaStore.UltimaPraticaSalvata!;
        var campoBusta = praticaSalvata.Documenti.Single(d => d.Id == "doc-busta").Campi.Single(c => c.Nome == "NettoMensile");
        var campoCu = praticaSalvata.Documenti.Single(d => d.Id == "doc-cu").Campi.Single(c => c.Nome == "NettoMensile");

        Assert.Contains("Da verificare", campoBusta.Nota);
        Assert.Contains("disaccordo cross-documento", campoBusta.Nota);
        Assert.True(campoBusta.Confidence <= 0.2, $"Confidence attesa <= 0.2, trovata {campoBusta.Confidence}.");

        // Il documento "di riferimento" (già estratto prima, non toccato da questa chiamata) va
        // marcato allo stesso modo: il disaccordo riguarda entrambi, non solo l'ultimo estratto.
        Assert.Contains("Da verificare", campoCu.Nota);
        Assert.True(campoCu.Confidence <= 0.2);

        Assert.Contains(auditTrail.ChiamateTool, c => c.Esito.Contains("IncongruenzeCrossDocumento"));
    }

    [Fact]
    public async Task Netto_concordante_entro_tolleranza_non_viene_marcato_ne_richiede_sospensione()
    {
        var praticaStore = new FakePraticaStore();
        var pratica = new Pratica("pratica-1", "tenant-1", Platea.DipendentePrivato,
        [
            new DocumentoPratica("doc-cu", TipoDocumento.CertificazioneUnica, "cu.pdf", "pdf",
                [new CampoEstratto("NettoMensile", "1750.00", 0.95, "doc-cu")]),
            new DocumentoPratica("doc-busta", TipoDocumento.BustaPaga, "busta.pdf", "pdf", []),
        ]);
        praticaStore.Seed(pratica);
        praticaStore.SeedDocumento("tenant-1", "doc-busta", "busta paga di test"u8.ToArray());

        // Scostamento sotto la tolleranza di default (5%): valori diversi ma coerenti (arrotondamenti).
        var campiBusta = new[] { new CampoEstratto("NettoMensile", "1760.00", 0.95, "doc-busta") };
        var extractor = new FakeDocumentExtractor(campiBusta);

        var tool = new EstraiDocumentoTool(
            new FakeAgenticContextProvider("tenant-1"), NullLogger<EstraiDocumentoTool>.Instance,
            praticaStore, extractor);

        var risultato = await tool.ExecuteAsync(ToolCall("""{"pratica_id":"pratica-1","documento_id":"doc-busta"}"""));

        Assert.False(risultato.RequestsSuspension);

        var praticaSalvata = praticaStore.UltimaPraticaSalvata!;
        var campoBusta = praticaSalvata.Documenti.Single(d => d.Id == "doc-busta").Campi.Single(c => c.Nome == "NettoMensile");
        var campoCu = praticaSalvata.Documenti.Single(d => d.Id == "doc-cu").Campi.Single(c => c.Nome == "NettoMensile");

        Assert.Null(campoBusta.Nota);
        Assert.Equal(0.95, campoBusta.Confidence);
        Assert.Null(campoCu.Nota);
    }

    /// <summary>
    /// R4 punto 2 (§4.4): un campo critico senza checksum (NettoMensile) presente in un solo
    /// documento della pratica non ha alcun modo di essere corroborato o smentito — né validazione
    /// di formato (nessun checksum esiste per un importo) né accordo cross-documento (serve un
    /// secondo documento, che qui non c'è). Va marcato esplicitamente, non lasciato passare perché
    /// "sembra" plausibile.
    /// </summary>
    [Fact]
    public async Task Campo_critico_senza_checksum_fonte_unica_viene_marcato_e_richiede_sospensione()
    {
        var praticaStore = new FakePraticaStore();
        praticaStore.Seed(PraticaConDocumento("doc-1", TipoDocumento.BustaPaga));
        praticaStore.SeedDocumento("tenant-1", "doc-1", "busta paga di test"u8.ToArray());

        var campi = new[] { new CampoEstratto("NettoMensile", "1600.00", 0.95, "doc-1") };
        var extractor = new FakeDocumentExtractor(campi);
        var auditTrail = new FakeCqsAuditTrail();

        var tool = new EstraiDocumentoTool(
            new FakeAgenticContextProvider("tenant-1"), NullLogger<EstraiDocumentoTool>.Instance,
            praticaStore, extractor, auditTrail);

        var risultato = await tool.ExecuteAsync(ToolCall("""{"pratica_id":"pratica-1","documento_id":"doc-1"}"""));

        Assert.True(risultato.RequestsSuspension, "Un campo critico fonte unica deve richiedere sospensione, non passare in silenzio.");

        var campo = praticaStore.UltimaPraticaSalvata!.Documenti.Single().Campi.Single(c => c.Nome == "NettoMensile");
        Assert.Contains("Da verificare", campo.Nota);
        Assert.Contains("fonte unica", campo.Nota);
        Assert.True(campo.Confidence <= 0.2, $"Confidence attesa <= 0.2, trovata {campo.Confidence}.");

        Assert.Contains(auditTrail.ChiamateTool, c => c.Esito.Contains("CampiFonteUnica"));
    }

    /// <summary>Il codice fiscale ha un checksum reale (FieldFormatValidator, Cqs.Core) — non fa parte dei campi "senza checksum" e non deve mai essere marcato fonte unica, anche in un solo documento.</summary>
    [Fact]
    public async Task Codice_fiscale_fonte_unica_non_viene_marcato()
    {
        var praticaStore = new FakePraticaStore();
        praticaStore.Seed(PraticaConDocumento("doc-1", TipoDocumento.BustaPaga));
        praticaStore.SeedDocumento("tenant-1", "doc-1", "busta paga di test"u8.ToArray());

        var campi = new[] { new CampoEstratto("CodiceFiscale", "RSSMRA80A01H501U", 0.95, "doc-1") };
        var extractor = new FakeDocumentExtractor(campi);

        var tool = new EstraiDocumentoTool(
            new FakeAgenticContextProvider("tenant-1"), NullLogger<EstraiDocumentoTool>.Instance,
            praticaStore, extractor);

        var risultato = await tool.ExecuteAsync(ToolCall("""{"pratica_id":"pratica-1","documento_id":"doc-1"}"""));

        Assert.False(risultato.RequestsSuspension);
        var campo = praticaStore.UltimaPraticaSalvata!.Documenti.Single().Campi.Single(c => c.Nome == "CodiceFiscale");
        Assert.Null(campo.Nota);
        Assert.Equal(0.95, campo.Confidence);
    }

    /// <summary>
    /// Task "fix falsi disaccordi cross-documento" (2026-07-24): <c>RitenuteIrpef</c>/<c>Addizionali</c>
    /// compaiono sia negli schemi MENSILI del pensionato (<c>ObisM</c>) sia in
    /// <c>CertificazioneUnica</c> (ANNUA) — lo stesso nome per due grandezze di periodo diverso.
    /// Prima del fix, un pensionato perfettamente coerente veniva comunque marcato "Da verificare" e
    /// mandato in HIL su ogni pratica, perché <c>CrossDocumentReconciler</c> confronta per nome
    /// esatto senza sapere che 134,84 (mensile) e 1752,92 (annuo) non sono la stessa grandezza.
    /// </summary>
    [Fact]
    public async Task Ritenute_irpef_e_addizionali_mensili_vs_annue_non_producono_falso_disaccordo()
    {
        var praticaStore = new FakePraticaStore();
        var pratica = new Pratica("pratica-1", "tenant-1", Platea.PensionatoInps,
        [
            new DocumentoPratica("doc-obism", TipoDocumento.ObisM, "obis.pdf", "pdf",
            [
                new CampoEstratto("RitenuteIrpef", "134.84", 0.95, "doc-obism"),
                new CampoEstratto("Addizionali", "12.14", 0.95, "doc-obism"),
            ]),
            new DocumentoPratica("doc-cu", TipoDocumento.CertificazioneUnica, "cu.pdf", "pdf", []),
        ]);
        praticaStore.Seed(pratica);
        praticaStore.SeedDocumento("tenant-1", "doc-cu", "certificazione unica di test"u8.ToArray());

        // Valori annui reali osservati dal vivo (scostamento ~1200% rispetto al mensile di ObisM se
        // confrontati per nome, senza che ci sia alcun errore di estrazione dietro).
        var campiCu = new[]
        {
            new CampoEstratto("RitenuteIrpef", "1752.92", 0.95, "doc-cu"),
            new CampoEstratto("Addizionali", "440.25", 0.95, "doc-cu"),
        };
        var extractor = new FakeDocumentExtractor(campiCu);
        var auditTrail = new FakeCqsAuditTrail();

        var tool = new EstraiDocumentoTool(
            new FakeAgenticContextProvider("tenant-1"), NullLogger<EstraiDocumentoTool>.Instance,
            praticaStore, extractor, auditTrail);

        var risultato = await tool.ExecuteAsync(ToolCall("""{"pratica_id":"pratica-1","documento_id":"doc-cu"}"""));

        Assert.False(risultato.RequestsSuspension, "Mensile vs annuo non è un disaccordo reale: non deve richiedere sospensione.");

        var praticaSalvata = praticaStore.UltimaPraticaSalvata!;
        var cuRitenute = praticaSalvata.Documenti.Single(d => d.Id == "doc-cu").Campi.Single(c => c.Nome == "RitenuteIrpef");
        var cuAddizionali = praticaSalvata.Documenti.Single(d => d.Id == "doc-cu").Campi.Single(c => c.Nome == "Addizionali");
        var obisRitenute = praticaSalvata.Documenti.Single(d => d.Id == "doc-obism").Campi.Single(c => c.Nome == "RitenuteIrpef");

        Assert.Null(cuRitenute.Nota);
        Assert.Equal(0.95, cuRitenute.Confidence);
        Assert.Null(cuAddizionali.Nota);
        Assert.Null(obisRitenute.Nota); // il documento già estratto non deve retroattivamente finire marcato.

        Assert.DoesNotContain(auditTrail.ChiamateTool, c => c.Esito.Contains("IncongruenzeCrossDocumento"));
    }

    /// <summary>
    /// Non-regressione (stesso task): <c>CessioniODelegheInCorso</c> è il caso cross-documento
    /// legittimo — stessa grandezza, stesso periodo, in qualunque documento compaia — e deve
    /// continuare a essere rilevato. Scenario reale del fascicolo 04 del corpus (333,75 € su ObisM,
    /// 0,00 € su ComunicazioneCedibilitaInps).
    /// </summary>
    [Fact]
    public async Task Cessioni_o_deleghe_in_corso_discordanti_continua_a_essere_rilevato()
    {
        var praticaStore = new FakePraticaStore();
        var pratica = new Pratica("pratica-1", "tenant-1", Platea.PensionatoInps,
        [
            new DocumentoPratica("doc-obism", TipoDocumento.ObisM, "obis.pdf", "pdf",
                [new CampoEstratto("CessioniODelegheInCorso", "333.75", 0.9, "doc-obism")]),
            new DocumentoPratica("doc-comunicazione", TipoDocumento.ComunicazioneCedibilitaInps, "comunicazione.pdf", "pdf", []),
        ]);
        praticaStore.Seed(pratica);
        praticaStore.SeedDocumento("tenant-1", "doc-comunicazione", "comunicazione di test"u8.ToArray());

        var campi = new[] { new CampoEstratto("CessioniODelegheInCorso", "0.00", 0.9, "doc-comunicazione") };
        var extractor = new FakeDocumentExtractor(campi);
        var auditTrail = new FakeCqsAuditTrail();

        var tool = new EstraiDocumentoTool(
            new FakeAgenticContextProvider("tenant-1"), NullLogger<EstraiDocumentoTool>.Instance,
            praticaStore, extractor, auditTrail);

        var risultato = await tool.ExecuteAsync(ToolCall("""{"pratica_id":"pratica-1","documento_id":"doc-comunicazione"}"""));

        Assert.True(risultato.RequestsSuspension, "Un disaccordo reale su CessioniODelegheInCorso deve continuare a richiedere sospensione.");

        var praticaSalvata = praticaStore.UltimaPraticaSalvata!;
        var campoComunicazione = praticaSalvata.Documenti.Single(d => d.Id == "doc-comunicazione").Campi.Single(c => c.Nome == "CessioniODelegheInCorso");
        var campoObisM = praticaSalvata.Documenti.Single(d => d.Id == "doc-obism").Campi.Single(c => c.Nome == "CessioniODelegheInCorso");

        Assert.Contains("disaccordo cross-documento", campoComunicazione.Nota ?? string.Empty);
        Assert.True(campoComunicazione.Confidence <= 0.2);
        Assert.Contains("disaccordo cross-documento", campoObisM.Nota ?? string.Empty);
        Assert.True(campoObisM.Confidence <= 0.2);

        Assert.Contains(auditTrail.ChiamateTool, c => c.Esito.Contains("IncongruenzeCrossDocumento"));
    }
}
