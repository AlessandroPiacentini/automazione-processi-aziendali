using System.ComponentModel;
using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace GECO.CRM.Web.Mcp;

/// <summary>
/// Il canale di eccezione — store minimale: creazione e
/// lettura. Scadenze automatiche e UI non sono implementate.
/// </summary>
[McpServerToolType]
public static class EscalationMcpTools
{
    [McpServerTool(Name = "outreach_create_escalation"), Description(
        "Apre un'escalation umana — RecommendedAction è obbligatoria: un'escalation che chiede 'cosa faccio?' non è utile.")]
    public static async Task<McpEscalationDto> CreateEscalation(
        IEscalationRepository escalationRepository,
        IUnitOfWork unitOfWork,
        [Description("ClaimNonVerificabile|RispostaAmbigua|ConflittoContatto|DeviazionePerimetro|SogliaMetrica|TesiInvalidata|Tracciamento.")] string type,
        [Description("Info|Decisione|Urgente.")] string severity,
        [Description("La domanda, in una frase.")] string question,
        [Description("Tutto ciò che serve per decidere.")] string context,
        [Description("Obbligatoria: la raccomandazione dell'agente.")] string recommendedAction,
        string? runId = null,
        string? contactId = null,
        string? verticalId = null,
        string? decisionId = null,
        [Description("JSON: alternative con pro/contro.")] string? options = null,
        [Description("Ore da adesso — omesso = nessuna scadenza.")] int? expiresInHours = null,
        [Description("Cosa succede se nessuno risponde entro la scadenza.")] string? defaultOnExpiry = null,
        CancellationToken cancellationToken = default)
    {
        if (!Enum.TryParse<EscalationType>(type, true, out var typeValue))
        {
            throw new McpException($"type '{type}' non valido.");
        }
        if (!Enum.TryParse<EscalationSeverity>(severity, true, out var severityValue))
        {
            throw new McpException($"severity '{severity}' non valida.");
        }

        Escalation escalation;
        try
        {
            escalation = Escalation.Create(
                typeValue, severityValue, question, context, recommendedAction,
                ParseGuidOrNull(runId, nameof(runId)), ParseGuidOrNull(contactId, nameof(contactId)),
                ParseGuidOrNull(verticalId, nameof(verticalId)), ParseGuidOrNull(decisionId, nameof(decisionId)),
                options, expiresInHours.HasValue ? DateTime.UtcNow.AddHours(expiresInHours.Value) : null, defaultOnExpiry);
        }
        catch (ArgumentException ex)
        {
            throw new McpException(ex.Message, ex);
        }

        await escalationRepository.AddAsync(escalation, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return ToDto(escalation);
    }

    [McpServerTool(Name = "outreach_list_escalations"), Description("Escalation aperte, filtrabili per severità.")]
    public static async Task<IReadOnlyList<McpEscalationDto>> ListEscalations(
        IEscalationRepository escalationRepository,
        [Description("Riservato per compatibilità futura con stati diversi da Aperta — oggi ignorato, l'elenco è sempre solo le aperte.")] string? status = null,
        [Description("Info|Decisione|Urgente.")] string? severity = null,
        CancellationToken cancellationToken = default)
    {
        EscalationSeverity? severityValue = null;
        if (!string.IsNullOrWhiteSpace(severity))
        {
            if (!Enum.TryParse<EscalationSeverity>(severity, true, out var parsed))
            {
                throw new McpException($"severity '{severity}' non valida.");
            }
            severityValue = parsed;
        }

        var escalations = await escalationRepository.GetOpenAsync(severityValue, cancellationToken);
        return escalations.Select(ToDto).ToList();
    }

    private static Guid? ParseGuidOrNull(string? value, string paramName) =>
        string.IsNullOrWhiteSpace(value) ? null : Guid.TryParse(value, out var id) ? id : throw new McpException($"{paramName} '{value}' non è un Guid valido.");

    private static McpEscalationDto ToDto(Escalation e) => new(
        e.Id, e.Type.ToString(), e.Severity.ToString(), e.RunId, e.ContactId, e.VerticalId, e.DecisionId,
        e.Question, e.Context, e.RecommendedAction, e.Options,
        e.ExpiresAt, e.DefaultOnExpiry, e.Status.ToString(), e.Resolution, e.CreatedAt, e.ResolvedAt);
}
