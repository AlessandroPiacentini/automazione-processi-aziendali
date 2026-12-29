using System.Text.Json;

namespace GECO.Omni.Workforce;

/// <summary>
/// L'envelope di un messaggio sul bus (doc 07 §1, <c>docs/workforce/schemas/message.schema.json</c>). <see cref="From"/>,
/// <see cref="Tenant"/> e <see cref="Trust"/> li imposta il sistema, mai l'agente.
/// </summary>
/// <param name="Id">Id del messaggio (<c>msg_…</c>), chiave di idempotenza.</param>
/// <param name="TraceId">Trace (<c>trc_…</c>).</param>
/// <param name="SpanId">Span (<c>spn_…</c>).</param>
/// <param name="ParentSpanId">Span padre, per deleghe e risposte.</param>
/// <param name="CorrelationId">Thread (<c>thr_…</c>): reply, risposte e approvazioni tornano al mittente originale.</param>
/// <param name="Tenant">Tenant del messaggio.</param>
/// <param name="From">Mittente.</param>
/// <param name="To">Destinatario.</param>
/// <param name="Type">Tipo.</param>
/// <param name="Priority">Priorità.</param>
/// <param name="Trust">Provenienza del contenuto.</param>
/// <param name="Payload">Contenuto, secondo il tipo (doc 07 §2).</param>
/// <param name="Decision">Decision record (FR-062): obbligatorio per <c>delegate</c>, <c>escalate</c>, <c>approval_request</c>, <c>complete</c>.</param>
/// <param name="ExpiresAt">Scadenza: obbligatoria per <c>ask</c> e <c>approval_request</c> (NFR-012).</param>
/// <param name="OnExpire">Cosa fare alla scadenza.</param>
/// <param name="CreatedAt">Creazione.</param>
public sealed record BusMessage(
    string Id,
    string TraceId,
    string SpanId,
    string? ParentSpanId,
    string? CorrelationId,
    string Tenant,
    BusAddress From,
    BusAddress To,
    MessageType Type,
    NotificationPriority Priority,
    TrustLevel Trust,
    JsonElement Payload,
    DecisionRecord? Decision,
    DateTimeOffset? ExpiresAt,
    ExpiryAction? OnExpire,
    DateTimeOffset CreatedAt);

/// <summary>Tipi di messaggio (doc 07 §2).</summary>
public enum MessageType
{
    /// <summary>Lavoro da fare.</summary>
    Task,
    /// <summary>Notifica al CEO.</summary>
    Notify,
    /// <summary>Domanda asincrona.</summary>
    Ask,
    /// <summary>Risposta a una domanda.</summary>
    Answer,
    /// <summary>Richiesta di approvazione.</summary>
    ApprovalRequest,
    /// <summary>Esito di un'approvazione.</summary>
    ApprovalResult,
    /// <summary>Delega a un riporto.</summary>
    Delegate,
    /// <summary>Escalation al responsabile.</summary>
    Escalate,
    /// <summary>Avanzamento.</summary>
    Progress,
    /// <summary>Task completato.</summary>
    Complete,
    /// <summary>Task fallito.</summary>
    Fail,
    /// <summary>Evento di sistema.</summary>
    Event,
    /// <summary>Messaggio laterale fra agenti (ORG-2).</summary>
    Lateral,
}

/// <summary>Provenienza del contenuto di un messaggio.</summary>
public enum TrustLevel
{
    /// <summary>Contenuto derivato da input esterni passati dalla quarantena (il valore di default: il più prudente).</summary>
    ExternalSanitized = 0,
    /// <summary>Contenuto interno (CEO, sistema, agenti senza input esterni).</summary>
    Internal = 1,
}

/// <summary>Azione alla scadenza di un <c>ask</c> o di un'<c>approval_request</c>.</summary>
public enum ExpiryAction
{
    /// <summary>Lascia perdere: il thread si chiude.</summary>
    Skip,
    /// <summary>Applica la risposta di default.</summary>
    DefaultAction,
    /// <summary>Sale al responsabile.</summary>
    Escalate,
}

/// <summary>Decision record (FR-062).</summary>
/// <param name="Rationale">Motivazione (almeno 10 caratteri).</param>
/// <param name="DiscardedAlternatives">Alternative scartate.</param>
/// <param name="InputRefs">Id dei messaggi/eventi su cui si basa.</param>
/// <param name="Confidence">Confidenza da 0 a 1, se dichiarata.</param>
public sealed record DecisionRecord(string Rationale, IReadOnlyList<string> DiscardedAlternatives, IReadOnlyList<string> InputRefs, double? Confidence = null);

/// <summary>Tipo di indirizzo sul bus.</summary>
public enum AddressKind
{
    /// <summary>Il CEO.</summary>
    User,
    /// <summary>Il Router.</summary>
    Router,
    /// <summary>Un componente di sistema (<c>system:&lt;nome&gt;</c>).</summary>
    System,
    /// <summary>Un agente (<c>agent:&lt;id&gt;</c>).</summary>
    Agent,
    /// <summary>Un reparto (<c>dept:&lt;id&gt;</c>).</summary>
    Department,
}

/// <summary>Un indirizzo sul bus: <c>user</c>, <c>router</c>, <c>system:x</c>, <c>agent:x</c>, <c>dept:x</c>.</summary>
/// <param name="Kind">Tipo.</param>
/// <param name="Id">Id, per i tipi che lo hanno.</param>
public readonly record struct BusAddress(AddressKind Kind, string? Id)
{
    /// <summary>Il CEO.</summary>
    public static BusAddress User { get; } = new(AddressKind.User, null);

    /// <summary>Il Router.</summary>
    public static BusAddress RouterAddress { get; } = new(AddressKind.Router, null);

    /// <summary>Un agente.</summary>
    public static BusAddress Agent(string agentId) => new(AddressKind.Agent, agentId);

    /// <summary>Un componente di sistema.</summary>
    public static BusAddress SystemComponent(string name) => new(AddressKind.System, name);

    /// <summary>Forma testuale (<c>agent:ops.calendario</c>).</summary>
    public override string ToString() => Kind switch
    {
        AddressKind.User => "user",
        AddressKind.Router => "router",
        AddressKind.System => "system:" + Id,
        AddressKind.Agent => "agent:" + Id,
        AddressKind.Department => "dept:" + Id,
        _ => "?",
    };

    /// <summary>Legge la forma testuale; null se malformata.</summary>
    public static BusAddress? TryParse(string? text)
    {
        if (text is null) return null;
        if (text == "user") return User;
        if (text == "router") return RouterAddress;
        var colon = text.IndexOf(':', StringComparison.Ordinal);
        if (colon <= 0 || colon == text.Length - 1) return null;
        var id = text[(colon + 1)..];
        return text[..colon] switch
        {
            "agent" => new BusAddress(AddressKind.Agent, id),
            "system" => new BusAddress(AddressKind.System, id),
            "dept" => new BusAddress(AddressKind.Department, id),
            _ => null,
        };
    }
}
