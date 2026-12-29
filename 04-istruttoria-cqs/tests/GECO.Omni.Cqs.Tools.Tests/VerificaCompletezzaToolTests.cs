using GECO.Omni.Abstractions;
using GECO.Omni.Cqs;
using GECO.Omni.Cqs.Tools.Tests.Fakes;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace GECO.Omni.Cqs.Tools.Tests;

public class VerificaCompletezzaToolTests
{
    private static AiToolCall ToolCall(string argumentsJson) => new()
    {
        FunctionName = VerificaCompletezzaTool.Name,
        CallId = "call-1",
        ArgumentsJson = argumentsJson,
    };

    [Fact]
    public async Task Pratica_incompleta_restituisce_mancanti_e_testo_integrazione()
    {
        var praticaStore = new FakePraticaStore();
        praticaStore.Seed(new Pratica("pratica-1", "tenant-1", Platea.DipendentePrivato, []));

        var esitoFisso = new CompletezzaResult(false, [TipoDocumento.BustaPaga], [], "Manca la busta paga.");
        var checker = new FakeCompletenessChecker(esitoFisso);

        var tool = new VerificaCompletezzaTool(
            new FakeAgenticContextProvider("tenant-1"), NullLogger<VerificaCompletezzaTool>.Instance,
            praticaStore, checker);

        var risultato = await tool.ExecuteAsync(ToolCall("""{"pratica_id":"pratica-1"}"""));

        Assert.NotEqual(ToolCallValidationStatus.Blocked, risultato.LogEntry.ValidationStatus);
        Assert.Contains("\"completa\":false", risultato.OutputJson);
        Assert.Contains("Manca la busta paga.", risultato.OutputJson);
        Assert.Equal("pratica-1", checker.UltimaPratica?.Id);
    }

    [Fact]
    public async Task Pratica_incompleta_registra_i_mancanti_nell_audit_trail()
    {
        var praticaStore = new FakePraticaStore();
        praticaStore.Seed(new Pratica("pratica-1", "tenant-1", Platea.DipendentePrivato, []));

        var esitoFisso = new CompletezzaResult(false, [TipoDocumento.BustaPaga], [], "Manca la busta paga.");
        var checker = new FakeCompletenessChecker(esitoFisso);
        var auditTrail = new FakeCqsAuditTrail();

        var tool = new VerificaCompletezzaTool(
            new FakeAgenticContextProvider("tenant-1"), NullLogger<VerificaCompletezzaTool>.Instance,
            praticaStore, checker, auditTrail);

        await tool.ExecuteAsync(ToolCall("""{"pratica_id":"pratica-1"}"""));

        var chiamata = Assert.Single(auditTrail.ChiamateTool);
        Assert.Equal("pratica-1", chiamata.PraticaId);
        Assert.Contains("Mancanti", chiamata.Esito);
    }

    [Fact]
    public async Task Pratica_incompleta_richiede_sospensione()
    {
        // R5 Parte B: la richiesta di integrazione non può più partire senza conferma umana —
        // l'orchestratore deve sospendere, non è più a discrezione dell'LLM.
        var praticaStore = new FakePraticaStore();
        praticaStore.Seed(new Pratica("pratica-1", "tenant-1", Platea.DipendentePrivato, []));

        var checker = new FakeCompletenessChecker(new CompletezzaResult(false, [TipoDocumento.BustaPaga], [], "Manca la busta paga."));
        var tool = new VerificaCompletezzaTool(
            new FakeAgenticContextProvider("tenant-1"), NullLogger<VerificaCompletezzaTool>.Instance,
            praticaStore, checker);

        var risultato = await tool.ExecuteAsync(ToolCall("""{"pratica_id":"pratica-1"}"""));

        Assert.True(risultato.RequestsSuspension);
    }

    [Fact]
    public async Task Pratica_completa_non_richiede_sospensione()
    {
        var praticaStore = new FakePraticaStore();
        praticaStore.Seed(new Pratica("pratica-1", "tenant-1", Platea.DipendentePrivato, []));

        var checker = new FakeCompletenessChecker(new CompletezzaResult(true, [], [], ""));
        var tool = new VerificaCompletezzaTool(
            new FakeAgenticContextProvider("tenant-1"), NullLogger<VerificaCompletezzaTool>.Instance,
            praticaStore, checker);

        var risultato = await tool.ExecuteAsync(ToolCall("""{"pratica_id":"pratica-1"}"""));

        Assert.False(risultato.RequestsSuspension);
    }

    [Fact]
    public async Task Pratica_inesistente_restituisce_errore()
    {
        var tool = new VerificaCompletezzaTool(
            new FakeAgenticContextProvider("tenant-1"), NullLogger<VerificaCompletezzaTool>.Instance,
            new FakePraticaStore(), new FakeCompletenessChecker(new CompletezzaResult(true, [], [], "")));

        var risultato = await tool.ExecuteAsync(ToolCall("""{"pratica_id":"non-esiste"}"""));

        Assert.Equal(ToolCallValidationStatus.Blocked, risultato.LogEntry.ValidationStatus);
    }
}
