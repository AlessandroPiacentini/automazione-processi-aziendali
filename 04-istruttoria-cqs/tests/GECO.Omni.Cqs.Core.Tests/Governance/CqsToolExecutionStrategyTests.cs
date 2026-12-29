using GECO.Omni.Abstractions;
using GECO.Omni.Cqs.Core;
using Xunit;

namespace GECO.Omni.Cqs.Core.Tests;

public class CqsToolExecutionStrategyTests
{
    [Theory]
    [InlineData("genera_fascicolo")]
    public async Task Tool_critico_sospende_il_run(string toolName)
    {
        var strategy = new CqsToolExecutionStrategy();

        var decisione = await strategy.RequestApprovalAsync(toolName, "{}");

        Assert.Equal(ToolApprovalDecision.Suspend, decisione);
    }

    /// <summary>
    /// FASE 10: screening_aml e valuta_coerenza non sono più bloccati a priori qui — decidono da soli,
    /// a valle del proprio risultato, tramite <c>ToolDispatchResult.RequestsSuspension</c> (l'unico
    /// meccanismo che può condizionare la sospensione all'esito effettivo, dato che questa strategia
    /// viene interpellata prima dell'esecuzione del tool).
    /// </summary>
    [Theory]
    [InlineData("screening_aml")]
    [InlineData("valuta_coerenza")]
    [InlineData("estrai_documento")]
    [InlineData("verifica_completezza")]
    [InlineData("calcola_quota_cedibile")]
    public async Task Tool_non_critico_e_approvato_automaticamente(string toolName)
    {
        var strategy = new CqsToolExecutionStrategy();

        var decisione = await strategy.RequestApprovalAsync(toolName, "{}");

        Assert.Equal(ToolApprovalDecision.Approved, decisione);
    }

    [Fact]
    public async Task Elenco_dei_tool_critici_e_configurabile()
    {
        var strategy = new CqsToolExecutionStrategy(new CqsToolExecutionStrategyOptions { ToolNamesCritici = ["calcola_quota_cedibile"] });

        Assert.Equal(ToolApprovalDecision.Suspend, await strategy.RequestApprovalAsync("calcola_quota_cedibile", "{}"));
        Assert.Equal(ToolApprovalDecision.Approved, await strategy.RequestApprovalAsync("screening_aml", "{}"));
    }
}
