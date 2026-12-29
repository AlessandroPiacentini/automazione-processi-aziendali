namespace GECO.CRM.Domain.Enums;

/// <summary>Filtri salvati della lista Contatti — combinazioni di stato/attività ricorrenti per l'operatore.</summary>
public enum SavedContactFilter
{
    None,
    /// <summary>Email nota e valida (Verificata/Probabile), nessuna EmailInviata e nessun SendJob InCoda, stage ancora lavorabile (non Risposto/CallFissata/NonInTarget/Vinto/Perso). Vedi ContactFilters.WhereDaScrivere.</summary>
    DaScrivere,
    /// <summary>EmailInviata o DmInviato presente, ma stage non ancora Risposto/CallFissata.</summary>
    InAttesaRisposta,
    /// <summary>Risposta con sentiment Positiva/Referral, non ancora CallFissata.</summary>
    Caldi,
    /// <summary>EmailStatus Bounced.</summary>
    BounceDaCorreggere
}
