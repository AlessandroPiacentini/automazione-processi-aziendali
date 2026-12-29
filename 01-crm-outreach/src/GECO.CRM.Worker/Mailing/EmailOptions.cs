namespace GECO.CRM.Worker.Mailing;

/// <summary>Sezione config <c>Outreach:Email:Smtp</c>. Password sempre da env (mai in appsettings.json).</summary>
public sealed class SmtpOptions
{
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 587;
    public bool UseStartTls { get; set; } = true;
    public string User { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string FromAddress { get; set; } = string.Empty;
    public string FromName { get; set; } = string.Empty;
    public string ReplyToAddress { get; set; } = string.Empty;
}

/// <summary>Sezione config <c>Outreach:Email:Imap</c>. Password sempre da env.</summary>
public sealed class ImapOptions
{
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 993;
    public string User { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string? SentFolderName { get; set; }
}

/// <summary>Sezione config <c>Outreach:Worker</c> — cap/ritmo dell'invio, non credenziali.</summary>
public sealed class OutboundWorkerOptions
{
    public int TickIntervalSeconds { get; set; } = 300;
    public int DailyCap { get; set; } = 25;
    public int MinDelayMs { get; set; } = 30000;
    public int MaxDelayMs { get; set; } = 75000;
    public bool DryRun { get; set; }
    public string? LogoPath { get; set; }
    /// <summary>Base per il link di disiscrizione GDPR: {PublicBaseUrl}/unsubscribe/{contactId}.</summary>
    public string PublicBaseUrl { get; set; } = "https://crm.example.com";

    // Soglie dei guard-rail G2/G3/G5/G10/G17 — valutate da GuardrailEvaluator, non qui: questa
    // classe resta la sola proprietaria della configurazione.
    public int PerDomainWeeklyCap { get; set; } = 2;
    public int PerCompanyActiveContactsCap { get; set; } = 2;
    public int QuietHoursStart { get; set; } = 8;
    public int QuietHoursEnd { get; set; } = 19;
    public bool SendOnWeekends { get; set; }
    public string TimeZoneId { get; set; } = "Europe/Rome";
    public int PerContactWindowDays { get; set; } = 14;
    public int MaxTouchesPerContact { get; set; } = 3;
    /// <summary>G7: cap giornaliero separato per le email EmailStatus=Probabile, oltre a richiedere soglie.consenti_email_probabili=true nel playbook del verticale.</summary>
    public int ProbableEmailDailyCap { get; set; } = 5;
}
