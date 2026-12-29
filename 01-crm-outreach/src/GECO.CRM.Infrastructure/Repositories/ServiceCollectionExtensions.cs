using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Anomalies;
using GECO.CRM.Infrastructure.EmailPatterns;
using GECO.CRM.Infrastructure.Experiments;
using GECO.CRM.Infrastructure.Guardrails;
using GECO.CRM.Infrastructure.Health;
using GECO.CRM.Infrastructure.Predictions;
using GECO.CRM.Infrastructure.Sequences;
using GECO.CRM.Infrastructure.Sourcing;
using Microsoft.Extensions.DependencyInjection;

namespace GECO.CRM.Infrastructure.Repositories;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddCrmRepositories(this IServiceCollection services)
    {
        services.AddScoped<IContactRepository, ContactRepository>();
        services.AddScoped<IActivityService, ActivityService>();
        services.AddScoped<ITemplateRepository, TemplateRepository>();
        services.AddScoped<ISendJobQueue, SendJobQueue>();
        services.AddScoped<IInboundMessageRepository, InboundMessageRepository>();
        services.AddScoped<IReminderRepository, ReminderRepository>();
        services.AddScoped<IVerticalRepository, VerticalRepository>();
        services.AddScoped<IPlaybookRepository, PlaybookRepository>();
        services.AddScoped<IAziendaRepository, AziendaRepository>();
        services.AddScoped<IAgentRunRepository, AgentRunRepository>();
        services.AddScoped<IAgentDecisionRepository, AgentDecisionRepository>();
        services.AddScoped<IPredictionRepository, PredictionRepository>();
        services.AddScoped<ICalibrationService, CalibrationService>();
        services.AddScoped<IEscalationRepository, EscalationRepository>();
        services.AddScoped<IGuardrailService, GuardrailService>();
        services.AddScoped<GuardrailEvaluator>();
        services.AddScoped<IForbiddenPhraseRepository, ForbiddenPhraseRepository>();
        services.AddScoped<PredictionResolverService>();
        services.AddScoped<IWorkerHeartbeatRepository, WorkerHeartbeatRepository>();
        services.AddScoped<HeartbeatService>();
        services.AddScoped<IWorkerHealthService, WorkerHealthService>();
        services.AddScoped<StuckRunReconciliationService>();
        services.AddScoped<AnomalyDetector>();
        services.AddScoped<IDomainEmailPatternRepository, DomainEmailPatternRepository>();
        services.AddScoped<EmailPatternLearner>();
        services.AddScoped<EmailDeducer>();
        services.AddScoped<ISequenceRepository, SequenceRepository>();
        services.AddScoped<SequenceEngineService>();
        services.AddScoped<ISourceCandidateRepository, SourceCandidateRepository>();
        services.AddScoped<CandidatePromotionService>();
        services.AddScoped<IDossierRepository, DossierRepository>();
        services.AddScoped<DossierService>();
        services.AddScoped<IMessageTemplateVersionRepository, MessageTemplateVersionRepository>();
        services.AddScoped<TemplateVersionService>();
        services.AddScoped<IStatsService, StatsService>();
        services.AddScoped<IAnalyticsService, AnalyticsService>();
        services.AddScoped<IUnitOfWork, UnitOfWork>();
        return services;
    }
}
