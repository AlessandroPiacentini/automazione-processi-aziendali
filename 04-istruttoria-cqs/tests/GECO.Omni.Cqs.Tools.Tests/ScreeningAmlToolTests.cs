using GECO.Omni.Abstractions;
using GECO.Omni.Cqs;
using GECO.Omni.Cqs.Tools.Tests.Fakes;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace GECO.Omni.Cqs.Tools.Tests;

public class ScreeningAmlToolTests
{
    private static AiToolCall ToolCall(string argumentsJson, string callId = "call-1") => new()
    {
        FunctionName = ScreeningAmlTool.Name,
        CallId = callId,
        ArgumentsJson = argumentsJson,
    };

    [Fact]
    public async Task TenantId_da_argomento_llm_viene_ignorato_conta_solo_il_contesto_server()
    {
        // FASE 5.4: un argomento tool che tenta di forzare un altro tenant deve essere ignorato.
        var contextProvider = new FakeAgenticContextProvider("tenant-legittimo");
        var amlService = new FakeAmlScreeningService(new AmlScreeningResult(false, null, LivelloRischio.Basso));
        var tool = new ScreeningAmlTool(contextProvider, NullLogger<ScreeningAmlTool>.Instance, amlService);

        var argomentiConTentativoDiSpoofing =
            """{"pratica_id":"pratica-1","cliente_id":"cliente-1","nominativo_completo":"Mario Rossi","tenant_id":"tenant-attaccante"}""";

        var risultato = await tool.ExecuteAsync(ToolCall(argomentiConTentativoDiSpoofing));

        Assert.DoesNotContain("tenant-attaccante", risultato.OutputJson);
        Assert.Contains("tenant-legittimo", risultato.OutputJson);
        Assert.Equal(1, contextProvider.ChiamateGetUserContext);
    }

    [Fact]
    public async Task Esecuzione_normale_restituisce_esito_dello_screening()
    {
        var contextProvider = new FakeAgenticContextProvider("tenant-1");
        var amlService = new FakeAmlScreeningService(new AmlScreeningResult(true, "PEP di test.", LivelloRischio.Alto));
        var tool = new ScreeningAmlTool(contextProvider, NullLogger<ScreeningAmlTool>.Instance, amlService);

        var risultato = await tool.ExecuteAsync(ToolCall("""{"pratica_id":"pratica-1","cliente_id":"cliente-1","nominativo_completo":"Giulia Ferrari"}"""));

        Assert.False(risultato.LogEntry.ValidationStatus == ToolCallValidationStatus.Blocked);
        Assert.Contains("\"match\":true", risultato.OutputJson);
        Assert.Contains("Alto", risultato.OutputJson);
        Assert.Equal("cliente-1", amlService.UltimoClienteId);
        Assert.Equal("Giulia Ferrari", amlService.UltimoNominativo);
    }

    /// <summary>FASE 10: la sospensione HIL è condizionata al match, non incondizionata sul nome del tool.</summary>
    [Fact]
    public async Task Match_richiede_sospensione_del_run()
    {
        var contextProvider = new FakeAgenticContextProvider("tenant-1");
        var amlService = new FakeAmlScreeningService(new AmlScreeningResult(true, "PEP di test.", LivelloRischio.Alto));
        var tool = new ScreeningAmlTool(contextProvider, NullLogger<ScreeningAmlTool>.Instance, amlService);

        var risultato = await tool.ExecuteAsync(ToolCall("""{"pratica_id":"pratica-1","cliente_id":"cliente-1","nominativo_completo":"Giulia Ferrari"}"""));

        Assert.True(risultato.RequestsSuspension);
    }

    [Fact]
    public async Task Nessun_match_non_richiede_sospensione_del_run()
    {
        var contextProvider = new FakeAgenticContextProvider("tenant-1");
        var amlService = new FakeAmlScreeningService(new AmlScreeningResult(false, null, LivelloRischio.Basso));
        var tool = new ScreeningAmlTool(contextProvider, NullLogger<ScreeningAmlTool>.Instance, amlService);

        var risultato = await tool.ExecuteAsync(ToolCall("""{"pratica_id":"pratica-1","cliente_id":"cliente-1","nominativo_completo":"Mario Rossi"}"""));

        Assert.False(risultato.RequestsSuspension);
    }

    [Fact]
    public async Task Esecuzione_normale_registra_la_chiamata_nell_audit_trail_della_pratica()
    {
        var contextProvider = new FakeAgenticContextProvider("tenant-1");
        var amlService = new FakeAmlScreeningService(new AmlScreeningResult(true, "PEP di test.", LivelloRischio.Alto));
        var auditTrail = new FakeCqsAuditTrail();
        var tool = new ScreeningAmlTool(contextProvider, NullLogger<ScreeningAmlTool>.Instance, amlService, auditTrail);

        await tool.ExecuteAsync(ToolCall("""{"pratica_id":"pratica-1","cliente_id":"cliente-1","nominativo_completo":"Giulia Ferrari"}"""));

        var chiamata = Assert.Single(auditTrail.ChiamateTool);
        Assert.Equal("pratica-1", chiamata.PraticaId);
        Assert.Equal(ScreeningAmlTool.Name, chiamata.NomeTool);
        Assert.Contains("Alto", chiamata.Esito);
    }

    [Fact]
    public async Task Argomenti_mancanti_restituiscono_errore_senza_chiamare_il_servizio()
    {
        var contextProvider = new FakeAgenticContextProvider("tenant-1");
        var amlService = new FakeAmlScreeningService(new AmlScreeningResult(false, null, LivelloRischio.Basso));
        var tool = new ScreeningAmlTool(contextProvider, NullLogger<ScreeningAmlTool>.Instance, amlService);

        var risultato = await tool.ExecuteAsync(ToolCall("""{"pratica_id":"pratica-1","cliente_id":"cliente-1"}"""));

        Assert.Equal(ToolCallValidationStatus.Blocked, risultato.LogEntry.ValidationStatus);
        Assert.Null(amlService.UltimoClienteId);
    }

    [Fact]
    public async Task Contesto_tenant_assente_restituisce_errore()
    {
        var contextProvider = new FakeAgenticContextProviderSenzaContesto();
        var amlService = new FakeAmlScreeningService(new AmlScreeningResult(false, null, LivelloRischio.Basso));
        var tool = new ScreeningAmlTool(contextProvider, NullLogger<ScreeningAmlTool>.Instance, amlService);

        var risultato = await tool.ExecuteAsync(ToolCall("""{"pratica_id":"pratica-1","cliente_id":"cliente-1","nominativo_completo":"Mario Rossi"}"""));

        Assert.Equal(ToolCallValidationStatus.Blocked, risultato.LogEntry.ValidationStatus);
        Assert.Null(amlService.UltimoClienteId);
    }

    [Fact]
    public void Tool_disabilitato_quando_il_servizio_aml_non_e_configurato()
    {
        var contextProvider = new FakeAgenticContextProvider("tenant-1");
        var tool = new ScreeningAmlTool(contextProvider, NullLogger<ScreeningAmlTool>.Instance, amlScreeningService: null);

        Assert.False(tool.IsEnabled());
    }

    private sealed class FakeAgenticContextProviderSenzaContesto : IAgenticContextProvider
    {
        public Task<AgenticUserContext?> GetUserContextAsync() => Task.FromResult<AgenticUserContext?>(null);
    }
}
