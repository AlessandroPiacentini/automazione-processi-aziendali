using GECO.Omni.Abstractions;
using GECO.Omni.Cqs;
using GECO.Omni.Cqs.Tools.Tests.Fakes;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace GECO.Omni.Cqs.Tools.Tests;

/// <summary>
/// Sessione dedicata (2026-07-24): <see cref="EstraiDocumentoTool"/> leggeva la pratica, riconciliava
/// e salvava senza alcun lock. Quando l'orchestratore dispatcha più <c>estrai_documento</c> nello
/// stesso turno (il caso normale — è il flusso di ogni fascicolo del corpus realistico), ogni chiamata
/// riconciliava contro uno stato letto PRIMA che le chiamate sorelle avessero salvato la propria
/// estrazione: una race lettura-modifica-scrittura, ultima-scrittura-vince, che fa sfuggire disaccordi
/// cross-documento reali. Confermato dal vivo sul fascicolo <c>04-pensionato-quota-satura-amato</c> del
/// corpus realistico: <c>CessioniODelegheInCorso</c> letto correttamente (333,75) da <c>ObisM</c> ma
/// sbagliato (0,00) da <c>ComunicazioneCedibilitaInps</c> — mai segnalato come disaccordo, nonostante
/// <see cref="CrossDocumentReconciler"/> lo avrebbe intercettato se avesse visto entrambi i documenti.
///
/// Questo test riproduce lo scenario minimale (due <c>estrai_documento</c> concorrenti sulla stessa
/// pratica, stesso campo, valori discordanti) e verifica che <see cref="IPraticaStore.UpdateAsync"/>
/// (lock per pratica) lo faccia emergere comunque — rosso prima del fix (<c>GetAsync</c>+<c>SaveAsync</c>
/// separati), verde dopo.
/// </summary>
public class EstraiDocumentoToolConcurrencyTests
{
    private static AiToolCall ToolCall(string documentoId) => new()
    {
        FunctionName = EstraiDocumentoTool.Name,
        CallId = $"call-{documentoId}",
        ArgumentsJson = $$"""{"pratica_id":"pratica-1","documento_id":"{{documentoId}}"}""",
    };

    [Fact]
    public async Task Estrazioni_concorrenti_sulla_stessa_pratica_rilevano_comunque_il_disaccordo_cross_documento()
    {
        var praticaStore = new FakePraticaStore();
        praticaStore.Seed(new Pratica("pratica-1", "tenant-1", Platea.PensionatoInps,
        [
            new DocumentoPratica("doc-obism", TipoDocumento.ObisM, "obis.pdf", "pdf", []),
            new DocumentoPratica("doc-comunicazione", TipoDocumento.ComunicazioneCedibilitaInps, "comunicazione.pdf", "pdf", []),
        ]));
        praticaStore.SeedDocumento("tenant-1", "doc-obism", "obis"u8.ToArray());
        praticaStore.SeedDocumento("tenant-1", "doc-comunicazione", "comunicazione"u8.ToArray());

        // Stesso campo, valori discordanti (>5% di scostamento) — lo scenario reale del fascicolo 04.
        var campiPerDocumento = new Dictionary<string, IReadOnlyList<CampoEstratto>>
        {
            ["doc-obism"] = [new CampoEstratto("CessioniODelegheInCorso", "333.75", 0.9, "doc-obism")],
            ["doc-comunicazione"] = [new CampoEstratto("CessioniODelegheInCorso", "0.00", 0.9, "doc-comunicazione")],
        };
        var extractor = new FakeDelayedMultiDocumentExtractor(campiPerDocumento, TimeSpan.FromMilliseconds(50));

        var tool = new EstraiDocumentoTool(
            new FakeAgenticContextProvider("tenant-1"), NullLogger<EstraiDocumentoTool>.Instance,
            praticaStore, extractor);

        var taskObisM = tool.ExecuteAsync(ToolCall("doc-obism"));
        var taskComunicazione = tool.ExecuteAsync(ToolCall("doc-comunicazione"));
        var risultatoObisM = await taskObisM;
        var risultatoComunicazione = await taskComunicazione;

        // Chi completa per SECONDO la propria sezione critica vede sempre la sorella già salvata,
        // a prescindere da quale delle due sia — quindi almeno una richiede sospensione.
        Assert.True(risultatoObisM.RequestsSuspension || risultatoComunicazione.RequestsSuspension,
            "Nessuna delle due estrazioni concorrenti ha rilevato il disaccordo cross-documento.");

        // Lo stato finale persistito deve avere ENTRAMBI i documenti marcati, non solo quello
        // dell'ultima chiamata a completare la propria sezione critica.
        var praticaFinale = await praticaStore.GetAsync("tenant-1", "pratica-1");
        Assert.NotNull(praticaFinale);

        var campoObisM = praticaFinale!.Documenti.Single(d => d.Id == "doc-obism").Campi.Single(c => c.Nome == "CessioniODelegheInCorso");
        var campoComunicazione = praticaFinale.Documenti.Single(d => d.Id == "doc-comunicazione").Campi.Single(c => c.Nome == "CessioniODelegheInCorso");

        Assert.Contains("disaccordo cross-documento", campoObisM.Nota ?? string.Empty);
        Assert.True(campoObisM.Confidence <= 0.2, $"Confidence attesa <= 0.2, trovata {campoObisM.Confidence}.");
        Assert.Contains("disaccordo cross-documento", campoComunicazione.Nota ?? string.Empty);
        Assert.True(campoComunicazione.Confidence <= 0.2, $"Confidence attesa <= 0.2, trovata {campoComunicazione.Confidence}.");
    }

    /// <summary>Non-regressione: senza alcun disaccordo, due estrazioni concorrenti sulla stessa pratica devono comunque conservare ENTRAMBI i documenti (nessun aggiornamento perso dalla race).</summary>
    [Fact]
    public async Task Estrazioni_concorrenti_senza_disaccordo_non_perdono_nessun_documento()
    {
        var praticaStore = new FakePraticaStore();
        praticaStore.Seed(new Pratica("pratica-1", "tenant-1", Platea.DipendentePrivato,
        [
            new DocumentoPratica("doc-a", TipoDocumento.BustaPaga, "busta.pdf", "pdf", []),
            new DocumentoPratica("doc-b", TipoDocumento.CertificazioneUnica, "cu.pdf", "pdf", []),
        ]));
        praticaStore.SeedDocumento("tenant-1", "doc-a", "a"u8.ToArray());
        praticaStore.SeedDocumento("tenant-1", "doc-b", "b"u8.ToArray());

        var campiPerDocumento = new Dictionary<string, IReadOnlyList<CampoEstratto>>
        {
            ["doc-a"] = [new CampoEstratto("TfrMaturato", "1800.00", 0.9, "doc-a")],
            ["doc-b"] = [new CampoEstratto("RedditoLavoroDipendenteIndeterminato", "20000.00", 0.9, "doc-b")],
        };
        var extractor = new FakeDelayedMultiDocumentExtractor(campiPerDocumento, TimeSpan.FromMilliseconds(50));

        var tool = new EstraiDocumentoTool(
            new FakeAgenticContextProvider("tenant-1"), NullLogger<EstraiDocumentoTool>.Instance,
            praticaStore, extractor);

        await Task.WhenAll(tool.ExecuteAsync(ToolCall("doc-a")), tool.ExecuteAsync(ToolCall("doc-b")));

        var praticaFinale = await praticaStore.GetAsync("tenant-1", "pratica-1");
        Assert.NotNull(praticaFinale);
        Assert.NotEmpty(praticaFinale!.Documenti.Single(d => d.Id == "doc-a").Campi);
        Assert.NotEmpty(praticaFinale.Documenti.Single(d => d.Id == "doc-b").Campi);
    }
}
