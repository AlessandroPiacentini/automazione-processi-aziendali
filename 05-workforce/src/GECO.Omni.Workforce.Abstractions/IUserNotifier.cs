namespace GECO.Omni.Workforce;

/// <summary>Consegna di una notifica al CEO (FR-006): Telegram, o un registro nei test.</summary>
public interface IUserNotifier
{
    /// <summary>Consegna la notifica. Non lancia per un errore del canale: lo restituisce nella ricevuta.</summary>
    ValueTask<NotificationReceipt> NotifyAsync(UserNotification notification, CancellationToken ct = default);
}

/// <summary>Una notifica al CEO.</summary>
/// <param name="From">Mittente: impostato dal sistema, mai dall'agente.</param>
/// <param name="Text">Testo.</param>
/// <param name="Priority">Priorità (doc 07 §5).</param>
/// <param name="Category">Categoria (doc 07 §2).</param>
/// <param name="CreatedAt">Quando è stata creata.</param>
public sealed record UserNotification(AgentIdentity From, string Text, NotificationPriority Priority, NotificationCategory Category, DateTimeOffset CreatedAt);

/// <summary>Ricevuta di consegna.</summary>
/// <param name="Delivered">Vero se il canale l'ha accettata.</param>
/// <param name="Detail">Id del messaggio sul canale, o motivo dell'errore.</param>
public sealed record NotificationReceipt(bool Delivered, string Detail);

/// <summary>Priorità di una notifica: <c>low</c> va nel digest, <c>urgent</c> passa anche il Non disturbare.</summary>
public enum NotificationPriority
{
    /// <summary>Raggruppata nel digest.</summary>
    Low,

    /// <summary>Subito, raggruppata per 60 s.</summary>
    Normal,

    /// <summary>Subito, con suono; passa il Non disturbare.</summary>
    Urgent,
}

/// <summary>Categoria di una notifica.</summary>
public enum NotificationCategory
{
    /// <summary>Informazione.</summary>
    Info,

    /// <summary>Esito di un task.</summary>
    Outcome,

    /// <summary>Anomalia operativa.</summary>
    Alert,

    /// <summary>Possibile tentativo di manipolazione o violazione di policy.</summary>
    Security,
}
