using System.ComponentModel;
using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Guardrails;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace GECO.CRM.Web.Mcp;

/// <summary>
/// Il kill switch via MCP — **solo disabilitazione**: nessun tool riabilita gli invii,
/// asimmetria voluta. La riabilitazione è esclusivamente umana, da `/outreach` o dalla env var.
/// </summary>
[McpServerToolType]
public static class GuardrailMcpTools
{
    [McpServerTool(Name = "outreach_disable_sending"), Description(
        "Ferma gli invii — globalmente o su un solo verticale. Nessun tool MCP riabilita: la riattivazione è solo umana (UI o env).")]
    public static async Task<McpGuardrailStateDto> DisableSending(
        IGuardrailService guardrailService,
        IVerticalRepository verticalRepository,
        [Description("Motivo — sempre obbligatorio per un'azione di sicurezza.")] string reason,
        [Description("Chiave del verticale da fermare; omesso = ferma tutto globalmente.")] string? verticalKey = null,
        CancellationToken cancellationToken = default)
    {
        string scope;
        if (string.IsNullOrWhiteSpace(verticalKey))
        {
            scope = GuardrailService.GlobalScope;
        }
        else
        {
            var vertical = await verticalRepository.GetByKeyAsync(VerticalMcpTools.NormalizeKey(verticalKey), cancellationToken)
                ?? throw new McpException($"Verticale '{verticalKey}' non trovato.");
            scope = GuardrailService.VerticalScope(vertical.Key);
        }

        try
        {
            await guardrailService.DisableAsync(scope, reason, "agent:mcp", cancellationToken);
        }
        catch (ArgumentException ex)
        {
            throw new McpException(ex.Message, ex);
        }

        var states = await guardrailService.GetAllStatesAsync(cancellationToken);
        return ToDto(states.Single(s => s.Scope == scope));
    }

    [McpServerTool(Name = "outreach_get_guardrail_state"), Description("Stato del kill switch — globale e per ogni verticale mai toccato.")]
    public static async Task<IReadOnlyList<McpGuardrailStateDto>> GetGuardrailState(
        IGuardrailService guardrailService,
        CancellationToken cancellationToken = default)
    {
        var states = await guardrailService.GetAllStatesAsync(cancellationToken);
        return states.Select(ToDto).ToList();
    }

    private static McpGuardrailStateDto ToDto(GuardrailState s) => new(
        s.Id, s.Scope, s.SendingEnabled, s.DisabledReason, s.DisabledBy, s.DisabledAt, s.UpdatedAt);
}
