using System.ComponentModel;
using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Repositories;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace GECO.CRM.Web.Mcp;

/// <summary>
/// La blacklist di frasi via MCP (G11) — **solo aggiunta e lettura**: nessun tool
/// disattiva una voce, indipendentemente da chi l'ha aggiunta. La disattivazione è
/// esclusivamente dalla UI autenticata (/impostazioni), che sola conosce l'identità OIDC reale.
/// </summary>
[McpServerToolType]
public static class ForbiddenPhraseMcpTools
{
    [McpServerTool(Name = "outreach_add_forbidden_phrase"), Description(
        "Aggiunge una frase alla blacklist (G11) — mai rimossa da qui: la disattivazione è solo dalla UI, da Alessandro.")]
    public static async Task<McpForbiddenPhraseDto> AddForbiddenPhrase(
        IForbiddenPhraseRepository repository,
        IVerticalRepository verticalRepository,
        IUnitOfWork unitOfWork,
        string phrase,
        string reason,
        [Description("Chiave del verticale; omessa = vietata globalmente su tutti i verticali.")] string? verticalKey = null,
        CancellationToken cancellationToken = default)
    {
        Guid? verticalId = null;
        if (!string.IsNullOrWhiteSpace(verticalKey))
        {
            var vertical = await verticalRepository.GetByKeyAsync(VerticalMcpTools.NormalizeKey(verticalKey), cancellationToken)
                ?? throw new McpException($"Verticale '{verticalKey}' non trovato.");
            verticalId = vertical.Id;
        }

        ForbiddenPhrase entry;
        try
        {
            entry = ForbiddenPhrase.Create(phrase, reason, addedBy: "Agent:MCP", verticalId);
        }
        catch (ArgumentException ex)
        {
            throw new McpException(ex.Message, ex);
        }

        await repository.AddAsync(entry, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return ToDto(entry);
    }

    [McpServerTool(Name = "outreach_list_forbidden_phrases"), Description("Elenca la blacklist di frasi (attive e disattivate) — globali più quelle del verticale indicato.")]
    public static async Task<IReadOnlyList<McpForbiddenPhraseDto>> ListForbiddenPhrases(
        IForbiddenPhraseRepository repository,
        IVerticalRepository verticalRepository,
        string? verticalKey = null,
        CancellationToken cancellationToken = default)
    {
        Guid? verticalId = null;
        if (!string.IsNullOrWhiteSpace(verticalKey))
        {
            var vertical = await verticalRepository.GetByKeyAsync(VerticalMcpTools.NormalizeKey(verticalKey), cancellationToken)
                ?? throw new McpException($"Verticale '{verticalKey}' non trovato.");
            verticalId = vertical.Id;
        }

        var phrases = await repository.ListAsync(verticalId, cancellationToken);
        return phrases.Select(ToDto).ToList();
    }

    private static McpForbiddenPhraseDto ToDto(ForbiddenPhrase p) => new(
        p.Id, p.VerticalId, p.Phrase, p.Reason, p.AddedBy, p.AddedAt, p.IsActive, p.DeactivatedBy, p.DeactivatedAt, p.DeactivationReason);
}
