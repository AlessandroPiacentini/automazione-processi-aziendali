namespace GECO.Omni.Workforce.Orchestration.Gateway;

/// <summary>Configurazione del Gateway verso il CEO.</summary>
public sealed class GatewayOptions
{
    /// <summary>L'unico utente del canale che il Gateway ascolta (NFR-005): l'id del CEO sul canale. Qualunque altro mittente è ignorato e segnalato.</summary>
    public required string CeoChannelUserId { get; init; }

    /// <summary>
    /// L'agente che fa da porta d'ingresso (il direttore generale): ogni messaggio del CEO senza un <c>@agente</c> va a lui, che lo capisce, risponde o lo passa a chi se ne occupa.
    /// Null = si usano le regole per parole chiave, il classificatore e, se serve, la domanda «a chi lo giro?».
    /// </summary>
    public string? FrontDoorAgent { get; init; }

    /// <summary>Tenant a cui vanno i messaggi del CEO senza un cliente indicato.</summary>
    public string DefaultTenant { get; init; } = "personale";

    /// <summary>Fuso del CEO: governa il Non disturbare, il digest e le ore mostrate.</summary>
    public TimeZoneInfo Zone { get; init; } = TimeZoneInfo.Utc;

    /// <summary>Inizio del Non disturbare (ora locale), o null se non c'è.</summary>
    public TimeSpan? DoNotDisturbStart { get; init; }

    /// <summary>Fine del Non disturbare (ora locale); può essere prima dell'inizio (a cavallo della mezzanotte).</summary>
    public TimeSpan? DoNotDisturbEnd { get; init; }

    /// <summary>Ogni quanto parte il digest delle notifiche <c>low</c> (ancorato alla mezzanotte locale).</summary>
    public TimeSpan DigestInterval { get; init; } = TimeSpan.FromHours(3);

    /// <summary>Lunghezza massima del testo di un messaggio verso il CEO.</summary>
    public int MaxTextLength { get; init; } = 3500;

    /// <summary>Confidenza minima del classificatore per instradare senza chiedere (doc 07 §4).</summary>
    public double MinClassifierConfidence { get; init; } = 0.75;

    /// <summary>Quanti messaggi al massimo prende dal bus a ogni giro.</summary>
    public int PumpBatchSize { get; init; } = 20;
}
