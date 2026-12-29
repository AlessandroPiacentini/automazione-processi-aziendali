using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;

namespace GECO.CRM.Web.Contracts;

public sealed record ActivityDto(
    Guid Id, ActivityType Type, ActivityChannel Channel, ActivityActor Actor, string? Text, DateTime Timestamp,
    ActivityOutcome? Outcome, string? TemplateKey, DateTime? ScheduledAt, CallEsito? CallEsito, BounceType? BounceType)
{
    public static ActivityDto FromDomain(Activity a) => new(
        a.Id, a.Type, a.Channel, a.Actor, a.Text, a.Timestamp, a.Outcome, a.TemplateKey, a.ScheduledAt, a.CallEsito, a.BounceType);
}

public sealed record AddActivityRequest(ActivityType Type, ActivityChannel Channel, ActivityActor Actor, string? Text);

/// <summary>Esito solo Vinto/Perso (deciso, niente "Da richiamare" né motivo strutturato), nota sempre obbligatoria. Compatibilità: vedi RecordCallRequest per l'esito granulare.</summary>
public sealed record RecordCallOutcomeRequest(Stage Outcome, string Note);

/// <summary>Registra una risposta con sentiment in un colpo — Channel solo Email o LinkedIn (DM).</summary>
public sealed record RecordReplyRequest(ActivityChannel Channel, string Text, ActivityOutcome? Outcome);

/// <summary>Fissa una call e/o ne registra l'esito granulare — se Esito è presente chiude/aggiorna, altrimenti (ri)fissa la data.</summary>
public sealed record RecordCallRequest(DateTime? ScheduledAt, CallEsito? Esito, string? Note);
