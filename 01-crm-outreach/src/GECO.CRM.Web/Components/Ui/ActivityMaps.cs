using GECO.CRM.Domain.Enums;

namespace GECO.CRM.Web.Components.Ui;

/// <summary>Icona + colore per tipo attività nella timeline.</summary>
public static class ActivityMaps
{
    public static (string Icon, string Variant) ForType(ActivityType type) => type switch
    {
        ActivityType.EmailInviata => ("mail", "neutral"),
        ActivityType.EmailBounce => ("mail-x", "danger"),
        ActivityType.EmailRisposta => ("reply", "success"),
        ActivityType.RichiestaLinkedIn => ("user-plus", "neutral"),
        ActivityType.LinkedInAccettato => ("user-check", "success"),
        ActivityType.DmInviato => ("message-square", "neutral"),
        ActivityType.DmRisposta => ("message-square-reply", "success"),
        ActivityType.CallFissata => ("calendar-clock", "brand-solid"),
        ActivityType.EsitoCall => ("phone", "info"),
        ActivityType.Nota => ("sticky-note", "neutral"),
        _ => ("circle-dot", "neutral")
    };

    public static string Title(ActivityType type) => type switch
    {
        ActivityType.EmailInviata => "Email inviata",
        ActivityType.EmailBounce => "Bounce email",
        ActivityType.EmailRisposta => "Risposta email",
        ActivityType.RichiestaLinkedIn => "Richiesta LinkedIn inviata",
        ActivityType.LinkedInAccettato => "Connessione LinkedIn accettata",
        ActivityType.DmInviato => "DM inviato",
        ActivityType.DmRisposta => "Risposta DM",
        ActivityType.CallFissata => "Call fissata",
        ActivityType.EsitoCall => "Esito call",
        ActivityType.Nota => "Nota",
        _ => type.ToString()
    };

    public static string ChannelLabel(ActivityChannel channel) => channel switch
    {
        ActivityChannel.Email => "Email",
        ActivityChannel.LinkedIn => "LinkedIn",
        ActivityChannel.Phone => "Telefono",
        ActivityChannel.Manuale => "Manuale",
        _ => channel.ToString()
    };

    public static string ActorLabel(ActivityActor actor) => actor switch
    {
        ActivityActor.Claude => "Claude",
        ActivityActor.Utente => "Alessandro",
        ActivityActor.Worker => "Worker",
        _ => actor.ToString()
    };
}
