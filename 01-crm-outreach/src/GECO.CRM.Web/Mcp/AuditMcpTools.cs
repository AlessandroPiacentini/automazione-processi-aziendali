using System.ComponentModel;
using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace GECO.CRM.Web.Mcp;

/// <summary>
/// Superficie MCP dell'audit trail. Nessun tool modifica o cancella una decisione — per
/// correggerne una si registra una nuova decisione DecisionType=Correction che referenzia la
/// precedente in Target (già imposto da AgentDecision.Create).
/// </summary>
[McpServerToolType]
public static class AuditMcpTools
{
    [McpServerTool(Name = "outreach_start_run"), Description(
        "Apre una sessione di lavoro di un agente. PlaybookVersion non è un parametro: il server lo risolve dal playbook attivo " +
        "del verticale al momento dell'apertura del run, e lo propaga a tutte le decisioni figlie.")]
    public static async Task<McpAgentRunDto> StartRun(
        IAgentRunRepository runRepository,
        IVerticalRepository verticalRepository,
        IPlaybookRepository playbookRepository,
        IUnitOfWork unitOfWork,
        [Description("Sourcing|Enrichment|Outreach|ResponseCheck|FollowUp|Analysis|Digest — stringa libera come da runbook.")] string runType,
        [Description("Sourcer|Qualifier|Researcher|Writer|Responder|Analyst.")] string role,
        [Description("Chiave del verticale (es. 'cqs'), opzionale.")] string? verticalKey = null,
        [Description("es. 'schedule:daily-0900', 'manual:nome', 'event:reply'. Omesso -> 'agent:mcp'.")] string? triggeredBy = null,
        [Description("Se un run con questa chiave esiste già, lo restituisce invece di aprirne uno nuovo — una sessione riavviata riprende, non duplica.")] string? idempotencyKey = null,
        CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrWhiteSpace(idempotencyKey))
        {
            var existingRun = await runRepository.GetByIdempotencyKeyAsync(idempotencyKey, cancellationToken);
            if (existingRun is not null)
            {
                return ToDto(existingRun);
            }
        }

        if (!Enum.TryParse<AgentRole>(role, true, out var roleValue))
        {
            throw new McpException($"role '{role}' non valido.");
        }

        Guid? verticalId = null;
        // "none" (mai stringa vuota): AgentDecision.Create richiede un PlaybookVersion non-blank su
        // OGNI decisione — un run senza verticale (o con verticale ma
        // ancora senza playbook attivo) deve comunque produrre decisioni valide, dichiarando
        // esplicitamente "nessun playbook" invece di andare in errore a metà audit trail.
        var playbookVersion = "none";
        if (!string.IsNullOrWhiteSpace(verticalKey))
        {
            var vertical = await verticalRepository.GetByKeyAsync(VerticalMcpTools.NormalizeKey(verticalKey), cancellationToken)
                ?? throw new McpException($"Verticale '{verticalKey}' non trovato.");
            verticalId = vertical.Id;

            var activePlaybook = await playbookRepository.GetActivePlaybookAsync(vertical.Id, cancellationToken);
            if (activePlaybook is not null)
            {
                playbookVersion = $"{vertical.Key}@{activePlaybook.Version}";
            }
        }

        AgentRun run;
        try
        {
            run = AgentRun.Create(
                runType, roleValue, string.IsNullOrWhiteSpace(triggeredBy) ? "agent:mcp" : triggeredBy, verticalId, playbookVersion,
                string.IsNullOrWhiteSpace(idempotencyKey) ? null : idempotencyKey);
        }
        catch (ArgumentException ex)
        {
            throw new McpException(ex.Message, ex);
        }

        await runRepository.AddAsync(run, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return ToDto(run);
    }

    [McpServerTool(Name = "outreach_record_decision"), Description(
        "Registra una decisione nella catena di audit — append-only, mai modificabile. PlaybookVersion è ereditato dal run, non un parametro.")]
    public static async Task<McpAgentDecisionDto> RecordDecision(
        IAgentRunRepository runRepository,
        IAgentDecisionRepository decisionRepository,
        IUnitOfWork unitOfWork,
        string runId,
        [Description("SelectSource|ScoreCompany|PickPerson|DeduceEmail|PickAngle|WriteMessage|ClassifyReply|ProposeChange|Skip|Escalate|Correction.")] string decisionType,
        [Description("es. 'Contact:{guid}', 'Azienda:{guid}', 'Playbook:dogane@4'.")] string target,
        string chosen,
        string reasoning,
        [Description("0-1.")] double confidence,
        string? alternativesJson = null,
        string? sourcesJson = null,
        string? assumptions = null,
        string? templateVersionId = null,
        string? modelId = null,
        [Description("Applied | Rejected | Deferred.")] string outcome = "Applied",
        [Description("Obbligatorio solo se decisionType=Correction: la decisione che questa corregge.")] string? supersedesDecisionId = null,
        CancellationToken cancellationToken = default)
    {
        var id = ParseGuidOrThrow(runId, nameof(runId));
        var run = await runRepository.GetByIdAsync(id, cancellationToken)
            ?? throw new McpException($"Run {runId} non trovato.");
        if (run.Status != RunStatus.InCorso)
        {
            throw new McpException($"Il run {runId} non è InCorso (stato attuale: {run.Status}): non si possono registrare nuove decisioni.");
        }
        if (!Enum.TryParse<DecisionType>(decisionType, true, out var decisionTypeValue))
        {
            throw new McpException($"decisionType '{decisionType}' non valido.");
        }

        var supersedesId = string.IsNullOrWhiteSpace(supersedesDecisionId) ? (Guid?)null : ParseGuidOrThrow(supersedesDecisionId, nameof(supersedesDecisionId));

        var sequenceNumber = run.DecisionsCount + 1;
        run.IncrementDecisionsCount();
        if (decisionTypeValue == DecisionType.Escalate)
        {
            run.IncrementEscalationsCount();
        }

        var pending = new PendingAgentDecision(
            run.Id, sequenceNumber, decisionTypeValue, target, chosen, outcome, reasoning, confidence, run.PlaybookVersion,
            alternativesJson, sourcesJson, assumptions, null, templateVersionId, modelId, supersedesId);

        AgentDecision decision;
        try
        {
            // AppendAsync fa il proprio SaveChanges interno (serve leggere PrevHash sotto lock e
            // persistere nello stesso istante): qui basta lasciare "run" tracciato con le modifiche
            // già applicate sopra, che vengono salvate nella stessa transazione della nuova decisione.
            decision = await decisionRepository.AppendAsync(pending, cancellationToken);
        }
        catch (ArgumentException ex)
        {
            throw new McpException(ex.Message, ex);
        }

        return ToDto(decision);
    }

    [McpServerTool(Name = "outreach_record_prediction"), Description("Registra cosa ci si aspetta da una decisione, entro quanti giorni.")]
    public static async Task<McpPredictionDto> RecordPrediction(
        IAgentDecisionRepository decisionRepository,
        IPredictionRepository predictionRepository,
        IUnitOfWork unitOfWork,
        string decisionId,
        [Description("ReplyProbability|PositiveReplyProbability|BounceRisk|FitAccuracy.")] string predictionType,
        [Description("0-1.")] double predictedValue,
        int horizonDays,
        string? predictedOutcome = null,
        CancellationToken cancellationToken = default)
    {
        var id = ParseGuidOrThrow(decisionId, nameof(decisionId));
        _ = await decisionRepository.GetByIdAsync(id, cancellationToken)
            ?? throw new McpException($"Decisione {decisionId} non trovata.");

        if (!Enum.TryParse<PredictionType>(predictionType, true, out var predictionTypeValue))
        {
            throw new McpException($"predictionType '{predictionType}' non valido.");
        }

        Prediction prediction;
        try
        {
            prediction = Prediction.Create(id, predictionTypeValue, predictedValue, DateTime.UtcNow.AddDays(horizonDays), predictedOutcome);
        }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new McpException(ex.Message, ex);
        }

        await predictionRepository.AddAsync(prediction, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return ToDto(prediction);
    }

    [McpServerTool(Name = "outreach_complete_run"), Description("Chiude con successo un run InCorso.")]
    public static async Task<McpAgentRunDto> CompleteRun(
        IAgentRunRepository runRepository,
        IUnitOfWork unitOfWork,
        string runId,
        string summaryText,
        double? estimatedCostUnits = null,
        CancellationToken cancellationToken = default)
    {
        var id = ParseGuidOrThrow(runId, nameof(runId));
        var run = await runRepository.GetByIdAsync(id, cancellationToken)
            ?? throw new McpException($"Run {runId} non trovato.");

        try
        {
            run.Complete(summaryText, estimatedCostUnits);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new McpException(ex.Message, ex);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ToDto(run);
    }

    [McpServerTool(Name = "outreach_fail_run"), Description("Chiude con esito di errore un run InCorso.")]
    public static async Task<McpAgentRunDto> FailRun(
        IAgentRunRepository runRepository,
        IUnitOfWork unitOfWork,
        string runId,
        string error,
        CancellationToken cancellationToken = default)
    {
        var id = ParseGuidOrThrow(runId, nameof(runId));
        var run = await runRepository.GetByIdAsync(id, cancellationToken)
            ?? throw new McpException($"Run {runId} non trovato.");

        try
        {
            run.Fail(error);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new McpException(ex.Message, ex);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ToDto(run);
    }

    [McpServerTool(Name = "outreach_get_run"), Description("Un run con tutte le sue decisioni, in ordine.")]
    public static async Task<McpAgentRunDetailDto> GetRun(
        IAgentRunRepository runRepository,
        IAgentDecisionRepository decisionRepository,
        string runId,
        CancellationToken cancellationToken = default)
    {
        var id = ParseGuidOrThrow(runId, nameof(runId));
        var run = await runRepository.GetByIdAsync(id, cancellationToken)
            ?? throw new McpException($"Run {runId} non trovato.");
        var decisions = await decisionRepository.GetByRunAsync(id, cancellationToken);

        return new McpAgentRunDetailDto(ToDto(run), decisions.Select(ToDto).ToList());
    }

    [McpServerTool(Name = "outreach_list_runs"), Description("Elenco run, filtrabile e paginato.")]
    public static async Task<McpAgentRunSearchResultDto> ListRuns(
        IAgentRunRepository runRepository,
        IVerticalRepository verticalRepository,
        string? runType = null,
        string? verticalKey = null,
        [Description("InCorso|Completato|Fallito|Interrotto.")] string? status = null,
        int page = 1,
        int pageSize = 25,
        CancellationToken cancellationToken = default)
    {
        Guid? verticalId = null;
        if (!string.IsNullOrWhiteSpace(verticalKey))
        {
            var vertical = await verticalRepository.GetByKeyAsync(VerticalMcpTools.NormalizeKey(verticalKey), cancellationToken)
                ?? throw new McpException($"Verticale '{verticalKey}' non trovato.");
            verticalId = vertical.Id;
        }

        RunStatus? statusValue = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<RunStatus>(status, true, out var parsed))
            {
                throw new McpException($"status '{status}' non valido.");
            }
            statusValue = parsed;
        }

        var result = await runRepository.SearchAsync(new AgentRunSearchQuery(runType, verticalId, statusValue, Page: page, PageSize: pageSize), cancellationToken);
        return new McpAgentRunSearchResultDto(result.TotalCount, result.Page, result.PageSize, result.Items.Select(ToDto).ToList());
    }

    [McpServerTool(Name = "outreach_get_decision_chain"), Description("\"Perché abbiamo scritto a questa persona?\" — la catena completa di decisioni collegate a un contatto.")]
    public static async Task<IReadOnlyList<McpAgentDecisionDto>> GetDecisionChain(
        IAgentDecisionRepository decisionRepository,
        string contactId,
        CancellationToken cancellationToken = default)
    {
        var id = ParseGuidOrThrow(contactId, nameof(contactId));
        var chain = await decisionRepository.GetDecisionChainForContactAsync(id, cancellationToken);
        return chain.Select(ToDto).ToList();
    }

    [McpServerTool(Name = "outreach_verify_audit_chain"), Description("Ricalcola l'intera catena di hash e segnala il primo record rotto, se esiste.")]
    public static async Task<McpChainVerificationDto> VerifyAuditChain(
        IAgentDecisionRepository decisionRepository,
        CancellationToken cancellationToken = default)
    {
        var result = await decisionRepository.VerifyChainAsync(cancellationToken);
        return new McpChainVerificationDto(result.Ok, result.FirstBrokenId, result.CheckedCount);
    }

    [McpServerTool(Name = "outreach_calibration_report"), Description(
        "ECE/Brier sulle predizioni risolte negli ultimi N giorni. predictionType omesso -> un report per ciascun tipo.")]
    public static async Task<IReadOnlyList<McpCalibrationReportDto>> CalibrationReport(
        ICalibrationService calibrationService,
        string? predictionType = null,
        int days = 90,
        CancellationToken cancellationToken = default)
    {
        var from = DateTime.UtcNow.AddDays(-days);
        var to = DateTime.UtcNow;

        IReadOnlyList<PredictionType> types;
        if (!string.IsNullOrWhiteSpace(predictionType))
        {
            if (!Enum.TryParse<PredictionType>(predictionType, true, out var typeValue))
            {
                throw new McpException($"predictionType '{predictionType}' non valido.");
            }
            types = [typeValue];
        }
        else
        {
            types = Enum.GetValues<PredictionType>();
        }

        var reports = new List<McpCalibrationReportDto>();
        foreach (var type in types)
        {
            var report = await calibrationService.GetCalibrationAsync(type, from, to, cancellationToken);
            reports.Add(ToDto(report));
        }
        return reports;
    }

    private static Guid ParseGuidOrThrow(string value, string paramName) =>
        Guid.TryParse(value, out var id) ? id : throw new McpException($"{paramName} '{value}' non è un Guid valido.");

    private static McpAgentRunDto ToDto(AgentRun r) => new(
        r.Id, r.RunType, r.Role.ToString(), r.VerticalId, r.PlaybookVersion, r.TriggeredBy,
        r.StartedAt, r.CompletedAt, r.Status.ToString(), r.Error,
        r.ItemsProcessed, r.DecisionsCount, r.EscalationsCount, r.EstimatedCostUnits, r.SummaryText);

    private static McpAgentDecisionDto ToDto(AgentDecision d) => new(
        d.Id, d.RunId, d.SequenceNumber, d.DecisionType.ToString(), d.Target, d.Chosen, d.Outcome,
        d.SupersedesDecisionId, d.Reasoning, d.AlternativesJson, d.SourcesJson, d.Confidence,
        d.Assumptions, d.PlaybookVersion, d.PromptVersion, d.TemplateVersionId, d.ModelId,
        d.InputHash, d.StateBeforeHash, d.StateAfterHash, d.PrevHash, d.Hash, d.Timestamp);

    private static McpPredictionDto ToDto(Prediction p) => new(
        p.Id, p.DecisionId, p.PredictionType.ToString(), p.PredictedValue, p.PredictedOutcome,
        p.HorizonAt, p.ActualOutcome, p.ResolvedAt, p.BrierScore);

    private static McpCalibrationReportDto ToDto(CalibrationReport r) => new(
        r.PredictionType.ToString(), r.Ece, r.AverageBrierScore, r.SampleCount,
        r.Bins.Select(b => new McpCalibrationBinDto(b.LowerBound, b.UpperBound, b.SampleCount, b.AveragePredicted, b.ActualRate)).ToList());
}
