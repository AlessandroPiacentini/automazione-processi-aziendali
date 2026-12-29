using GECO.Omni.Judge;
using GECO.Omni.Judge.Core.Calibration;
using GECO.Omni.Judge.Core.Judges;
using GECO.Omni.Judge.Core.Pipelines;
using GECO.Omni.Judge.Core.Pipelines.Steps;
using GECO.Omni.Judge.Core.Policies;
using GECO.Omni.Judge.Core.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace GECO.Omni.Judge.Core;

/// <summary>Extension methods per registrare la pipeline di giudizio nel container DI.</summary>
public static class JudgeCoreServiceExtensions
{
    /// <summary>
    /// Registra la pipeline di giudizio con opzioni bindate dalla sezione <c>GECOOmniJudge</c>.
    /// Va combinato con almeno una rubrica (es. <c>AddFileSystemRubrics</c>) e, per le API a
    /// caso persistente, con un backend di storage (es. <c>AddSqliteJudgeStore</c>).
    /// </summary>
    public static IServiceCollection AddOmniJudgeCore(this IServiceCollection services, IConfiguration config)
    {
        services.Configure<JudgeCoreOptions>(config.GetSection("GECOOmniJudge"));
        return RegisterCore(services);
    }

    /// <summary>Registra la pipeline di giudizio con opzioni programmatiche.</summary>
    public static IServiceCollection AddOmniJudgeCore(this IServiceCollection services, Action<JudgeCoreOptions>? configure = null)
    {
        if (configure is not null)
            services.Configure(configure);

        return RegisterCore(services);
    }

    private static IServiceCollection RegisterCore(IServiceCollection services)
    {
        services.AddSingleton(sp =>
            new EvidenceScrubber(sp.GetRequiredService<IOptions<JudgeCoreOptions>>().Value.AdditionalScrubPatterns));

        services.AddSingleton<IJudgeAiClientResolver, JudgeAiClientResolver>();
        services.AddSingleton<IJudge, LlmJudge>();
        services.AddSingleton<HeuristicJudge>();
        services.AddSingleton<IHeuristicJudge>(sp => sp.GetRequiredService<HeuristicJudge>());

        services.AddSingleton<IJudgePolicy, ReportOnlyPolicy>();
        services.AddSingleton<IJudgePolicy, ThresholdGatePolicy>();
        services.AddSingleton<IJudgePolicy, CriterionSeverityAlertPolicy>();
        services.AddSingleton<IJudgePolicy, AutoDiagnosePolicy>();

        // §E13: sempre attivi (come VerdictValidationStep/PolicyStep), no-op internamente quando
        // manca lo storico (nessun IVerdictStore registrato, o zero feedback per judge/rubrica).
        services.AddSingleton<IAgreementRateCalibrator, AgreementRateCalibrator>();
        services.AddSingleton<ICalibrationReport, CalibrationReport>();

        // Ordine di registrazione = ordine di esecuzione (§6.1): l'IEnumerable<IJudgmentPipelineStep>
        // risolto da JudgmentPipeline segue l'ordine con cui gli step sono aggiunti qui.
        // CaseCorrelationStep/StorageStep/AuditStep colmano un gap tra design e implementazione
        // presente da E2: IVerdictStore.SaveAsync/SaveDiagnosisAsync e IJudgeAuditLog non erano mai
        // invocati da nessun punto della pipeline reale. DiagnosisStep (E11) si inserisce tra
        // PolicyStep e StorageStep, così una diagnosi prodotta viene persistita nello stesso giro.
        // CalibrationStep (E13) segue VerdictValidationStep e precede PolicyStep, come da §6.1.
        services.AddSingleton<IJudgmentPipelineStep, ValidationStep>();
        services.AddSingleton<IJudgmentPipelineStep, RubricResolutionStep>();
        services.AddSingleton<IJudgmentPipelineStep, EvidenceCollectionStep>();
        services.AddSingleton<IJudgmentPipelineStep, EvidenceNormalizationStep>();
        services.AddSingleton<IJudgmentPipelineStep, EvidenceBudgetStep>();
        services.AddSingleton<IJudgmentPipelineStep, JudgeStep>();
        services.AddSingleton<IJudgmentPipelineStep, CaseCorrelationStep>();
        services.AddSingleton<IJudgmentPipelineStep, VerdictValidationStep>();
        services.AddSingleton<IJudgmentPipelineStep, CalibrationStep>();
        services.AddSingleton<IJudgmentPipelineStep, PolicyStep>();
        services.AddSingleton<IJudgmentPipelineStep, DiagnosisStep>();
        services.AddSingleton<IJudgmentPipelineStep, StorageStep>();
        services.AddSingleton<IJudgmentPipelineStep, AuditStep>();

        services.AddSingleton<JudgmentPipeline>();
        services.AddSingleton<IJudgeService, JudgeService>();

        return services;
    }
}
