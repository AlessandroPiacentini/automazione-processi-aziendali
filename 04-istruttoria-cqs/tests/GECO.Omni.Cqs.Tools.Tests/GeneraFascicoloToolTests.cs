using GECO.Omni.Abstractions;
using GECO.Omni.Cqs;
using GECO.Omni.Cqs.Tools.Tests.Fakes;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace GECO.Omni.Cqs.Tools.Tests;

public class GeneraFascicoloToolTests
{
    private static AiToolCall ToolCall(string argumentsJson) => new()
    {
        FunctionName = GeneraFascicoloTool.Name,
        CallId = "call-1",
        ArgumentsJson = argumentsJson,
    };

    [Fact]
    public async Task Generazione_riuscita_restituisce_coda_e_fascicolo()
    {
        var praticaStore = new FakePraticaStore();
        praticaStore.Seed(new Pratica("pratica-1", "tenant-1", Platea.DipendentePrivato, []));

        var esitoFisso = new FascicoloResult("pratica-1", "privato", """{"praticaId":"pratica-1"}""", ["doc-1"]);
        var builder = new FakeFascicoloBuilder(esitoFisso);

        var tool = new GeneraFascicoloTool(
            new FakeAgenticContextProvider("tenant-1"), NullLogger<GeneraFascicoloTool>.Instance,
            praticaStore, builder);

        var risultato = await tool.ExecuteAsync(ToolCall("""{"pratica_id":"pratica-1"}"""));

        Assert.NotEqual(ToolCallValidationStatus.Blocked, risultato.LogEntry.ValidationStatus);
        Assert.Contains("\"coda\":\"privato\"", risultato.OutputJson);
        Assert.Contains("doc-1", risultato.OutputJson);
        Assert.Equal("pratica-1", builder.UltimaPratica?.Id);
    }

    [Fact]
    public async Task Generazione_riuscita_registra_la_coda_nell_audit_trail()
    {
        var praticaStore = new FakePraticaStore();
        praticaStore.Seed(new Pratica("pratica-1", "tenant-1", Platea.DipendentePrivato, []));

        var esitoFisso = new FascicoloResult("pratica-1", "privato", """{"praticaId":"pratica-1"}""", ["doc-1"]);
        var builder = new FakeFascicoloBuilder(esitoFisso);
        var auditTrail = new FakeCqsAuditTrail();

        var tool = new GeneraFascicoloTool(
            new FakeAgenticContextProvider("tenant-1"), NullLogger<GeneraFascicoloTool>.Instance,
            praticaStore, builder, auditTrail);

        await tool.ExecuteAsync(ToolCall("""{"pratica_id":"pratica-1"}"""));

        var chiamata = Assert.Single(auditTrail.ChiamateTool);
        Assert.Equal("pratica-1", chiamata.PraticaId);
        Assert.Contains("privato", chiamata.Esito);
    }

    [Fact]
    public async Task Pratica_inesistente_restituisce_errore()
    {
        var tool = new GeneraFascicoloTool(
            new FakeAgenticContextProvider("tenant-1"), NullLogger<GeneraFascicoloTool>.Instance,
            new FakePraticaStore(), new FakeFascicoloBuilder(new FascicoloResult("", "", "{}", [])));

        var risultato = await tool.ExecuteAsync(ToolCall("""{"pratica_id":"non-esiste"}"""));

        Assert.Equal(ToolCallValidationStatus.Blocked, risultato.LogEntry.ValidationStatus);
    }

    [Fact]
    public void Tool_disabilitato_quando_il_fascicolo_builder_non_e_configurato()
    {
        var tool = new GeneraFascicoloTool(
            new FakeAgenticContextProvider("tenant-1"), NullLogger<GeneraFascicoloTool>.Instance,
            new FakePraticaStore(), fascicoloBuilder: null);

        Assert.False(tool.IsEnabled());
    }
}
