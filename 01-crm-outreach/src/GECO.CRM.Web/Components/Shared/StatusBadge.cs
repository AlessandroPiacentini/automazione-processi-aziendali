using GECO.CRM.Domain.Enums;

namespace GECO.CRM.Web.Components.Shared;

/// <summary>Classi Bootstrap per i badge colorati di stato — l'Excel legacy usava un semaforo per stato, qui riprodotto con badge.</summary>
public static class StatusBadge
{
    /// <summary>Priorità operativa di uno stage — 0 = più "caldo" (CallFissata) — usata per l'ordinamento in lista e la copertura per azienda.</summary>
    public static int StageRank(Stage stage) => stage switch
    {
        Stage.CallFissata => 0,
        Stage.Risposto => 1,
        Stage.Accettato => 2,
        Stage.Contattato => 3,
        Stage.Nuovo => 4,
        _ => 5
    };

    public static string StageClass(Stage stage) => stage switch
    {
        Stage.Nuovo => "bg-secondary",
        Stage.Contattato => "bg-info text-dark",
        Stage.Accettato => "bg-primary",
        Stage.Risposto => "bg-success",
        Stage.CallFissata => "bg-success",
        Stage.NonInTarget => "bg-dark",
        Stage.Vinto => "bg-success",
        Stage.Perso => "bg-danger",
        _ => "bg-secondary"
    };

    public static string EmailStatusClass(EmailStatus status) => status switch
    {
        EmailStatus.DaReperire => "bg-secondary",
        EmailStatus.Probabile => "bg-warning text-dark",
        EmailStatus.Consegnata => "bg-info text-dark",
        EmailStatus.Verificata => "bg-success",
        EmailStatus.Bounced => "bg-danger",
        EmailStatus.NonValida => "bg-dark",
        _ => "bg-secondary"
    };

    public static string LinkedInStatusClass(LinkedInStatus status) => status switch
    {
        LinkedInStatus.NonInviato => "bg-secondary",
        LinkedInStatus.InSospeso => "bg-warning text-dark",
        LinkedInStatus.Accettato => "bg-success",
        LinkedInStatus.Bloccato => "bg-danger",
        LinkedInStatus.NonCollegabile => "bg-dark",
        _ => "bg-secondary"
    };

    public static string SendStatusClass(SendStatus status) => status switch
    {
        SendStatus.InCoda => "bg-secondary",
        SendStatus.Inviata => "bg-success",
        SendStatus.Fallita => "bg-danger",
        _ => "bg-secondary"
    };

    /// <summary>Colore = significato, mai decorativo: verde positivo, rosso negativo.</summary>
    public static string OutcomeClass(ActivityOutcome outcome) => outcome switch
    {
        ActivityOutcome.Positiva => "bg-success",
        ActivityOutcome.Referral => "bg-success",
        ActivityOutcome.Negativa => "bg-danger",
        ActivityOutcome.NonRecapitabile => "bg-dark",
        ActivityOutcome.Neutra => "bg-secondary",
        _ => "bg-secondary"
    };

    public static string CallEsitoClass(CallEsito esito) => esito switch
    {
        CallEsito.Vinta => "bg-success",
        CallEsito.Persa => "bg-danger",
        CallEsito.NoShow => "bg-dark",
        CallEsito.InCorso => "bg-info text-dark",
        CallEsito.Rimandata => "bg-warning text-dark",
        _ => "bg-secondary"
    };

    /// <summary>Pill dedicata per template (vertici/operations/it) — riconosce le 3 varianti CQS seminate dal TemplateKey convenzionale (cqs-vertici/cqs-operations/cqs-it); altrimenti neutro.</summary>
    public static string TemplateKeyClass(string? templateKey)
    {
        if (string.IsNullOrEmpty(templateKey))
        {
            return "bg-secondary";
        }

        var key = templateKey.ToLowerInvariant();
        if (key.Contains("vertici")) return "bg-primary";
        if (key.Contains("operations")) return "bg-info text-dark";
        if (key.Contains("it")) return "bg-success";
        return "bg-secondary";
    }
}
