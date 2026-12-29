namespace GECO.CRM.Infrastructure.Guardrails;

/// <summary>
/// Soglie per <see cref="GuardrailEvaluator"/> — costruite dal chiamante (il Worker, dal proprio
/// <c>OutboundWorkerOptions</c>) invece di essere lette da configurazione qui: tiene
/// <see cref="GuardrailEvaluator"/> senza dipendenze da <c>IConfiguration</c>/opzioni, e il Worker resta
/// l'unico proprietario della configurazione (nessuna seconda classe di opzioni che legga la stessa
/// sezione appsettings, che andrebbe fuori sincrono).
/// </summary>
public sealed record GuardrailThresholds(
    int DailyCap, int SentToday,
    int PerDomainWeeklyCap, int PerCompanyActiveContactsCap,
    int QuietHoursStart, int QuietHoursEnd, bool SendOnWeekends, string TimeZoneId,
    int PerContactWindowDays, int MaxTouchesPerContact,
    int ProbableEmailDailyCap = 5, int SentProbableToday = 0);
