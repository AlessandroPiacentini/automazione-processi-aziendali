namespace GECO.CRM.Web.Components.Pages.Contacts;

/// <summary>Modalità del drawer condiviso di azioni rapide sul contatto — usato sia dal menu riga di Contatti sia dalla barra azioni di Dettaglio contatto.</summary>
public enum QuickActionMode
{
    None,
    Create,
    Edit,
    SendEmail,
    RegisterReply,
    ScheduleCall,
    RecordCallOutcome,
    NewReminder,
    ChangeStage
}
