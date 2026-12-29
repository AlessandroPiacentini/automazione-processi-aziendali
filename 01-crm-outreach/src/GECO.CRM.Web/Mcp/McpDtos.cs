namespace GECO.CRM.Web.Mcp;

// DTO dedicati ai tool MCP (namespace separato dai Contracts REST): tipi di ritorno concreti,
// non `object`, altrimenti l'SDK non genera l'output schema e il client non riceve StructuredContent.

public sealed record McpContactSummaryDto(
    Guid Id, string? Company, string FullName, string? Role, string? Email,
    string EmailStatus, string Stage, string Segment, string? Phone,
    string LinkedInStatus, string Owner, DateTime UpdatedAt);

public sealed record McpContactSearchResultDto(int TotalCount, int Page, int PageSize, IReadOnlyList<McpContactSummaryDto> Items);

public sealed record McpActivityDto(
    Guid Id, string Type, string Channel, string Actor, string? Text, DateTime Timestamp,
    string? Outcome, string? TemplateKey, DateTime? ScheduledAt, string? CallEsito, string? BounceType);

public sealed record McpContactDetailDto(
    Guid Id, string? Company, string FullName, string? Role, string? Email,
    string EmailStatus, string? EmailSource, string? Phone, string Source, string Segment,
    string Stage, string? LinkedInUrl, string LinkedInStatus, bool DmSent, DateTime? DmSentAt,
    string Owner, string? TemplateKey, string? TemplateVariant, bool Consent, bool Unsubscribed,
    DateTime CreatedAt, DateTime UpdatedAt, IReadOnlyList<McpActivityDto> Activities);

public sealed record McpTemplateSummaryDto(string Key, string Subject, string Segment, string Variant, DateTime CreatedAt, DateTime UpdatedAt);

public sealed record McpSendJobResultDto(Guid Id, Guid ContactId, string TemplateKey, string Status, DateTime ScheduledAt);

/// <summary>outreach_queue_send — Created=false quando IdempotencyKey combaciava con un job già esistente, restituito com'era.</summary>
public sealed record McpQueueSendResultDto(Guid Id, Guid ContactId, string TemplateKey, string Status, DateTime ScheduledAt, bool Created, string? IdempotencyKey);

public sealed record McpCampaignStatsDto(
    int TotalContacts,
    IReadOnlyDictionary<string, int> ByStage,
    IReadOnlyDictionary<string, int> ByEmailStatus,
    int EmailsSent,
    int Bounces,
    int Replies,
    IReadOnlyDictionary<string, int> BySource,
    int ContactsWithEmailNeverSent,
    IReadOnlyList<string> QuarantinedDomains);

public sealed record McpReminderDto(Guid Id, Guid ContactId, DateTime DueDate, string Text, string Status, string CreatedBy, DateTime CreatedAt);

public sealed record McpInboundMessageDto(Guid Id, Guid? ContactId, string FromAddress, string? Subject, string Type, DateTime ReceivedAt, string RawContent);

public sealed record McpChannelFunnelDto(int Sent, int? ContactsReached, int Replies, int Positive, int Referrals, int Calls);

public sealed record McpTemplatePerformanceDto(string TemplateKey, int Sent, int Replies, int Positive, int Referrals, int Calls, double ResponseRate, double PositiveRate);

public sealed record McpAnalyticsDto(McpChannelFunnelDto DmFunnel, McpChannelFunnelDto MailFunnel, IReadOnlyList<McpTemplatePerformanceDto> ByTemplate);

public sealed record McpRecordSendResultDto(Guid ContactId, string TemplateKey, DateTime SentAt, string EmailStatus, Guid ActivityId, Guid? BounceActivityId);

/// <summary>Riga di input per outreach_import_sends — contactId o email (uno dei due, non entrambi omessi): mai un match indovinato su nome, per non ripetere l'incidente di dedup su email placeholder.</summary>
public sealed record McpSendImportRow(
    string? ContactId,
    string? Email,
    string TemplateKey,
    DateTime SentAt,
    string DeliveryStatus,
    string? BounceReason);

public sealed record McpImportSendsResultDto(int Imported, int Failed, IReadOnlyList<string> Errors);

public sealed record McpDeleteResultDto(bool Deleted);

public sealed record McpDuplicateGroupDto(IReadOnlyList<McpContactSummaryDto> Contacts, Guid SuggestedWinnerId);

public sealed record McpFindDuplicatesResultDto(IReadOnlyList<McpDuplicateGroupDto> Groups);

public sealed record McpMergeContactsResultDto(Guid KeptId, Guid RemovedId, string RemovedFullName, string? RemovedCompany);

public sealed record McpTemplateDetailDto(string Key, string Subject, string HtmlBody, string Segment, string Variant, DateTime CreatedAt, DateTime UpdatedAt);

public sealed record McpRenderedEmailDto(string Subject, string HtmlBody, string PlainTextBody);

public sealed record McpActivityFeedItemDto(
    Guid Id, Guid ContactId, string Type, string Channel, string Actor, string? Text, DateTime Timestamp,
    string? Outcome, string? TemplateKey, DateTime? ScheduledAt, string? CallEsito, string? BounceType);

public sealed record McpActivityFeedResultDto(int TotalCount, int Page, int PageSize, IReadOnlyList<McpActivityFeedItemDto> Items);

/// <summary>Riga di input per outreach_bulk_upsert — stessa semantica di outreach_upsert_contact: contactId, altrimenti email, altrimenti fullName+company, altrimenti crea.</summary>
public sealed record McpContactUpsertRow(
    string? ContactId,
    string? FullName,
    string? Company,
    string? Role,
    string? Segment,
    string? Source,
    string? Owner,
    string? Phone,
    string? Email,
    string? EmailSource,
    string? TemplateVariant);

public sealed record McpBulkUpsertResultDto(int Created, int Updated, int Failed, IReadOnlyList<string> Errors);

public sealed record McpMigrationResultDto(string Name, int AffectedCount, IReadOnlyList<string> Log);

public sealed record McpExportResultDto(string Format, string Include, int ContactCount, int ActivityCount, string Content);

public sealed record McpVerticalDto(Guid Id, string Key, string Name, string Status, DateTime CreatedAt, DateTime UpdatedAt, DateTime? ActivatedAt, string? PauseReason);

public sealed record McpPlaybookDto(
    Guid Id, Guid VerticalId, int Version, Guid? PreviousVersionId, bool IsSuperseded,
    string ContentJson, string ChangeReason, string? VersionLabel, string CreatedBy, DateTime CreatedAt, Guid? DerivedFromAnalysisId);

/// <summary>outreach_get_vertical — ActivePlaybook è null se il verticale non ha ancora un playbook.</summary>
public sealed record McpVerticalDetailDto(McpVerticalDto Vertical, McpPlaybookDto? ActivePlaybook);

public sealed record McpValidatePlaybookResultDto(bool Ready, IReadOnlyList<string> Missing);

public sealed record McpAziendaDto(
    Guid Id, Guid VerticalId, string Name, string NameNormalized, string? PartitaIva, string? Website,
    string? EmailDomain, string? City, string? Province, int? Employees, decimal? Revenue,
    int FitScore, string? FitReason, string Status, string? DiscardReason,
    string SourceName, string? SourceUrl, DateTime CreatedAt, DateTime UpdatedAt);

public sealed record McpAziendaSearchResultDto(int TotalCount, int Page, int PageSize, IReadOnlyList<McpAziendaDto> Items);

/// <summary>outreach_get_azienda — Contacts sono i contatti collegati; per il dossier vedi outreach_get_dossier.</summary>
public sealed record McpAziendaDetailDto(McpAziendaDto Azienda, IReadOnlyList<McpContactSummaryDto> Contacts);

/// <summary>Created=false quando il dedup su partitaIva/nome normalizzato ha trovato un'azienda esistente e l'ha aggiornata invece di duplicarla.</summary>
public sealed record McpUpsertAziendaResultDto(McpAziendaDto Azienda, bool Created);

public sealed record McpAgentRunDto(
    Guid Id, string RunType, string Role, Guid? VerticalId, string PlaybookVersion, string TriggeredBy,
    DateTime StartedAt, DateTime? CompletedAt, string Status, string? Error,
    int ItemsProcessed, int DecisionsCount, int EscalationsCount, double EstimatedCostUnits, string? SummaryText);

public sealed record McpAgentDecisionDto(
    Guid Id, Guid RunId, int SequenceNumber, string DecisionType, string Target, string Chosen, string Outcome,
    Guid? SupersedesDecisionId, string Reasoning, string? AlternativesJson, string? SourcesJson, double Confidence,
    string? Assumptions, string PlaybookVersion, string? PromptVersion, string? TemplateVersionId, string? ModelId,
    string InputHash, string StateBeforeHash, string StateAfterHash, string PrevHash, string Hash, DateTime Timestamp);

public sealed record McpAgentRunDetailDto(McpAgentRunDto Run, IReadOnlyList<McpAgentDecisionDto> Decisions);

public sealed record McpAgentRunSearchResultDto(int TotalCount, int Page, int PageSize, IReadOnlyList<McpAgentRunDto> Items);

public sealed record McpPredictionDto(
    Guid Id, Guid DecisionId, string PredictionType, double PredictedValue, string? PredictedOutcome,
    DateTime HorizonAt, bool? ActualOutcome, DateTime? ResolvedAt, double? BrierScore);

public sealed record McpChainVerificationDto(bool Ok, Guid? FirstBrokenId, int CheckedCount);

public sealed record McpCalibrationBinDto(double LowerBound, double UpperBound, int SampleCount, double AveragePredicted, double ActualRate);

public sealed record McpCalibrationReportDto(string PredictionType, double Ece, double AverageBrierScore, int SampleCount, IReadOnlyList<McpCalibrationBinDto> Bins);

public sealed record McpGuardrailStateDto(
    Guid Id, string Scope, bool SendingEnabled, string? DisabledReason, string? DisabledBy, DateTime? DisabledAt, DateTime UpdatedAt);

public sealed record McpForbiddenPhraseDto(
    Guid Id, Guid? VerticalId, string Phrase, string Reason, string AddedBy, DateTime AddedAt,
    bool IsActive, string? DeactivatedBy, DateTime? DeactivatedAt, string? DeactivationReason);

public sealed record McpWorkerHealthDto(
    string WorkerName, string InstanceId, DateTime LastBeatAt, long AgeSeconds, bool IsHealthy,
    string Status, string? LastTickSummary, string Version);

public sealed record McpEmailVerificationResultDto(
    Guid ContactId, string Status, string? Detail, string Provider, DateTime CheckedAt, string NewEmailStatus);

public sealed record McpBulkVerifyResultDto(int VerifiedCount, IReadOnlyList<McpEmailVerificationResultDto> Results);

public sealed record McpDomainEmailPatternDto(string Domain, string Pattern, int ConfirmedSamples, double Confidence, DateTime LastUpdatedAt);

public sealed record McpEmailDeductionDto(string? Email, string Status, string? Pattern, double Confidence);

public sealed record McpSequenceStepDto(Guid Id, int Order, int DelayDays, string TemplateKey, string Channel, string Condition);

public sealed record McpSequenceDto(Guid Id, Guid VerticalId, string Key, string Name, bool IsActive, int Version, IReadOnlyList<McpSequenceStepDto> Steps);

public sealed record McpSequenceEnrollmentDto(
    Guid Id, Guid ContactId, Guid SequenceId, int CurrentStep, DateTime? NextStepDueAt, string Status, string? StopReason, DateTime EnrolledAt);

public sealed record McpSequenceEnrollmentPageDto(IReadOnlyList<McpSequenceEnrollmentDto> Items, int TotalCount, int Page, int PageSize);

public sealed record McpAddCandidatesResultDto(int Created, int Duplicates);

public sealed record McpSourceCandidateDto(
    Guid Id, Guid VerticalId, string RawName, string? PartitaIva, string? EmailDomain, string SourceName, string? SourceUrl,
    string DedupKey, string Status, Guid? PromotedToAziendaId, string? DiscardReason, DateTime CreatedAt);

public sealed record McpSourceCandidatePageDto(IReadOnlyList<McpSourceCandidateDto> Items, int TotalCount, int Page, int PageSize);

public sealed record McpDossierDto(
    Guid Id, Guid AziendaId, Guid? ContactId, int Version, bool IsSuperseded, string Depth,
    string ContentJson, string SourcesJson, double Confidence, bool InvalidatesThesis, DateTime CreatedAt, DateTime? ExpiresAt);

public sealed record McpEscalationDto(
    Guid Id, string Type, string Severity, Guid? RunId, Guid? ContactId, Guid? VerticalId, Guid? DecisionId,
    string Question, string Context, string RecommendedAction, string? Options,
    DateTime? ExpiresAt, string? DefaultOnExpiry, string Status, string? Resolution, DateTime CreatedAt, DateTime? ResolvedAt);
