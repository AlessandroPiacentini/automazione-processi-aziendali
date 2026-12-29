using GECO.Omni.Abstractions;
using GECO.Omni.Cqs;
using GECO.Omni.Cqs.Tools.Tests.Fakes;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace GECO.Omni.Cqs.Tools.Tests;

public class ValutaCoerenzaToolTests
{
    private static AiToolCall ToolCall(string argumentsJson) => new()
    {
        FunctionName = ValutaCoerenzaTool.Name,
        CallId = "call-1",
        ArgumentsJson = argumentsJson,
    };

    [Fact]
    public async Task Fascicolo_coerente_restituisce_coerente_true()
    {
        var praticaStore = new FakePraticaStore();
        praticaStore.Seed(new Pratica("pratica-1", "tenant-1", Platea.DipendentePrivato, []));

        var gate = new FakeCoerenzaDocumentaleGate(new CoerenzaResult(true, [], []));
        var tool = new ValutaCoerenzaTool(
            new FakeAgenticContextProvider("tenant-1"), NullLogger<ValutaCoerenzaTool>.Instance,
            praticaStore, gate);

        var risultato = await tool.ExecuteAsync(ToolCall("""{"pratica_id":"pratica-1"}"""));

        Assert.NotEqual(ToolCallValidationStatus.Blocked, risultato.LogEntry.ValidationStatus);
        Assert.Contains("\"coerente\":true", risultato.OutputJson);
    }

    [Fact]
    public async Task Fascicolo_incoerente_caso_5_restituisce_coerente_false_con_incongruenze()
    {
        var praticaStore = new FakePraticaStore();
        praticaStore.Seed(new Pratica("pratica-1", "tenant-1", Platea.DipendentePrivato, []));

        var gate = new FakeCoerenzaDocumentaleGate(new CoerenzaResult(
            false,
            ["coerenza-reddito: il netto in busta (1.200) non coincide con la CU (1.600)."],
            ["Gate: criterio gating 'coerenza-reddito' fallito."]));

        var tool = new ValutaCoerenzaTool(
            new FakeAgenticContextProvider("tenant-1"), NullLogger<ValutaCoerenzaTool>.Instance,
            praticaStore, gate);

        var risultato = await tool.ExecuteAsync(ToolCall("""{"pratica_id":"pratica-1"}"""));

        Assert.Contains("\"coerente\":false", risultato.OutputJson);
        Assert.Contains("coerenza-reddito", risultato.OutputJson);
    }

    [Fact]
    public async Task Fascicolo_incoerente_registra_il_verdetto_gate_nell_audit_trail()
    {
        var praticaStore = new FakePraticaStore();
        praticaStore.Seed(new Pratica("pratica-1", "tenant-1", Platea.DipendentePrivato, []));

        var gate = new FakeCoerenzaDocumentaleGate(new CoerenzaResult(
            false,
            ["coerenza-reddito: il netto in busta (1.200) non coincide con la CU (1.600)."],
            ["Gate: criterio gating 'coerenza-reddito' fallito."]));
        var auditTrail = new FakeCqsAuditTrail();

        var tool = new ValutaCoerenzaTool(
            new FakeAgenticContextProvider("tenant-1"), NullLogger<ValutaCoerenzaTool>.Instance,
            praticaStore, gate, auditTrail);

        await tool.ExecuteAsync(ToolCall("""{"pratica_id":"pratica-1"}"""));

        var verdetto = Assert.Single(auditTrail.VerdettiJudge);
        Assert.Equal("pratica-1", verdetto.PraticaId);
        Assert.Equal("cqs-coerenza-documentale", verdetto.RubricId);
        Assert.Equal("Gate", verdetto.Outcome);
    }

    [Fact]
    public async Task Pratica_inesistente_restituisce_errore()
    {
        var tool = new ValutaCoerenzaTool(
            new FakeAgenticContextProvider("tenant-1"), NullLogger<ValutaCoerenzaTool>.Instance,
            new FakePraticaStore(), new FakeCoerenzaDocumentaleGate(new CoerenzaResult(true, [], [])));

        var risultato = await tool.ExecuteAsync(ToolCall("""{"pratica_id":"non-esiste"}"""));

        Assert.Equal(ToolCallValidationStatus.Blocked, risultato.LogEntry.ValidationStatus);
    }
}
