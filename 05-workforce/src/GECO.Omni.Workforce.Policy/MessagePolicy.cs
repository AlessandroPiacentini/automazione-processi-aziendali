using GECO.Omni.Workforce.Domain;

namespace GECO.Omni.Workforce.Policy;

/// <summary>
/// Le regole del Bus su ogni messaggio (doc 04 §2, doc 07 §1). Chi invia è già stato stabilito dal sistema (<see cref="BusMessage.From"/>
/// non viene mai dall'agente): qui si verifica che quel mittente possa mandare <b>quel tipo</b> a <b>quel destinatario</b>.
/// ORG-1 delega solo ai riporti diretti; ORG-2 laterale solo se elencata da entrambi; ORG-3 escalation solo al responsabile
/// (al CEO se non ne ha); ORG-8 niente fra tenant; FR-062 decision record; NFR-012 scadenza e <c>onExpire</c>.
/// </summary>
public sealed class MessagePolicy : IMessagePolicy
{
    private const int MinRationaleLength = 10;

    private static readonly HashSet<MessageType> AgentMayEmit =
    [
        MessageType.Notify, MessageType.Ask, MessageType.ApprovalRequest, MessageType.Delegate, MessageType.Escalate,
        MessageType.Progress, MessageType.Complete, MessageType.Fail, MessageType.Lateral,
    ];

    private static readonly HashSet<MessageType> UserMayEmit = [MessageType.Task, MessageType.Answer, MessageType.ApprovalResult];

    private static readonly HashSet<MessageType> RouterMayEmit = [MessageType.Task];

    private static readonly HashSet<MessageType> NeedsDecision =
        [MessageType.Delegate, MessageType.Escalate, MessageType.ApprovalRequest, MessageType.Complete];

    private static readonly HashSet<MessageType> NeedsExpiry = [MessageType.Ask, MessageType.ApprovalRequest];

    private readonly IAgentRegistry _agents;
    private readonly ITenantWorkGate? _gate;

    /// <summary>Crea la policy sull'organigramma dato.</summary>
    public MessagePolicy(IAgentRegistry agents, ITenantWorkGate? gate = null)
    {
        _agents = agents ?? throw new ArgumentNullException(nameof(agents));
        _gate = gate;
    }

    /// <inheritdoc />
    public MessageVerdict Evaluate(BusMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (!Identifiers.IsValidTenantId(message.Tenant))
            return MessageVerdict.Reject("Tenant non valido.");
        if (string.IsNullOrWhiteSpace(message.Id) || string.IsNullOrWhiteSpace(message.TraceId) || string.IsNullOrWhiteSpace(message.SpanId))
            return MessageVerdict.Reject("Id, trace o span mancanti.");

        var shape = CheckShape(message);
        if (shape is not null)
            return shape;

        if (message.Type is MessageType.Task or MessageType.Delegate && message.To.Kind == AddressKind.Agent && _gate?.RejectWork(message.Tenant) is { } closed)
            return MessageVerdict.Reject(closed);

        // Un collector consegna dati del mondo esterno: a un agente che li riceve il compito deve portare il trust «esterno», così la contaminazione non si perde mai per strada (T1, T4).
        if (message.Type == MessageType.Task && message.From.Kind == AddressKind.System && message.To.Kind == AddressKind.Agent && message.Trust != TrustLevel.ExternalSanitized
            && message.From.Id is { } sender && sender.StartsWith("collector.", StringComparison.Ordinal))
            return MessageVerdict.Reject("Un collector consegna contenuti esterni: il compito deve avere trust «esterno».");

        return message.From.Kind switch
        {
            AddressKind.Agent => EvaluateFromAgent(message),
            AddressKind.User => UserMayEmit.Contains(message.Type) ? CheckRecipientExists(message) : MessageVerdict.Reject($"Il CEO non può emettere '{message.Type}'."),
            AddressKind.Router => RouterMayEmit.Contains(message.Type) ? CheckRecipientExists(message) : MessageVerdict.Reject($"Il Router non può emettere '{message.Type}'."),
            AddressKind.System => CheckRecipientExists(message),
            _ => MessageVerdict.Reject("Mittente non ammesso."),
        };
    }

    private static MessageVerdict? CheckShape(BusMessage m)
    {
        if (NeedsDecision.Contains(m.Type))
        {
            if (m.Decision is null || string.IsNullOrWhiteSpace(m.Decision.Rationale) || m.Decision.Rationale.Trim().Length < MinRationaleLength)
                return MessageVerdict.Reject($"'{m.Type}' richiede un decision record con una motivazione (FR-062).");
            if (m.Decision.Confidence is < 0 or > 1)
                return MessageVerdict.Reject("Confidenza fuori da 0..1.");
        }

        if (NeedsExpiry.Contains(m.Type))
        {
            if (m.ExpiresAt is null || m.OnExpire is null || string.IsNullOrWhiteSpace(m.CorrelationId))
                return MessageVerdict.Reject($"'{m.Type}' richiede scadenza, onExpire e correlationId (NFR-012).");
            if (m.ExpiresAt <= m.CreatedAt)
                return MessageVerdict.Reject("La scadenza è già passata.");
        }

        if (m.From.Kind is AddressKind.Agent or AddressKind.System && string.IsNullOrWhiteSpace(m.From.Id))
            return MessageVerdict.Reject("Mittente senza id.");
        if (m.To.Kind is AddressKind.Agent or AddressKind.System or AddressKind.Department && string.IsNullOrWhiteSpace(m.To.Id))
            return MessageVerdict.Reject("Destinatario senza id.");
        return null;
    }

    private MessageVerdict EvaluateFromAgent(BusMessage m)
    {
        if (!AgentMayEmit.Contains(m.Type))
            return MessageVerdict.Reject($"Un agente non può emettere '{m.Type}'.");

        var sender = _agents.Find(m.Tenant, m.From.Id!);
        if (sender is null)
            return MessageVerdict.Reject("Mittente sconosciuto nel tenant.");
        if (sender.State is not (AgentState.Active or AgentState.Probation))
            return MessageVerdict.Reject("Il mittente non è in servizio.");

        switch (m.Type)
        {
            case MessageType.Notify or MessageType.Ask or MessageType.ApprovalRequest:
                return m.To.Kind == AddressKind.User ? MessageVerdict.Ok : MessageVerdict.Reject($"'{m.Type}' va al CEO.");

            case MessageType.Delegate:
                if (m.To.Kind != AddressKind.Agent)
                    return MessageVerdict.Reject("Si delega a un agente.");
                var target = _agents.Find(m.Tenant, m.To.Id!);
                if (target is null)
                    return MessageVerdict.Reject("Destinatario sconosciuto nel tenant (ORG-1, ORG-8).");
                return string.Equals(target.ReportsTo, sender.Identity.AgentId, StringComparison.Ordinal)
                    ? MessageVerdict.Ok
                    : MessageVerdict.Reject("Si delega solo ai propri riporti diretti (ORG-1).");

            case MessageType.Escalate:
                if (sender.ReportsTo is null)
                    return m.To.Kind == AddressKind.User ? MessageVerdict.Ok : MessageVerdict.Reject("Chi riporta al CEO scala al CEO (ORG-3).");
                return m.To.Kind == AddressKind.Agent && string.Equals(m.To.Id, sender.ReportsTo, StringComparison.Ordinal)
                    ? MessageVerdict.Ok
                    : MessageVerdict.Reject("Si scala solo al proprio responsabile diretto (ORG-3).");

            case MessageType.Lateral:
                if (m.To.Kind != AddressKind.Agent)
                    return MessageVerdict.Reject("Un messaggio laterale va a un agente.");
                var peer = _agents.Find(m.Tenant, m.To.Id!);
                if (peer is null)
                    return MessageVerdict.Reject("Destinatario sconosciuto nel tenant (ORG-8).");
                return sender.LateralRelations.Contains(peer.Identity.AgentId, StringComparer.Ordinal)
                       && peer.LateralRelations.Contains(sender.Identity.AgentId, StringComparer.Ordinal)
                    ? MessageVerdict.Ok
                    : MessageVerdict.Reject("Relazione laterale non prevista da entrambi i manifest (ORG-2).");

            default: // Progress, Complete, Fail: al committente del task, che può essere un agente, il CEO o il sistema
                return m.To.Kind switch
                {
                    AddressKind.User or AddressKind.Router or AddressKind.System => MessageVerdict.Ok,
                    AddressKind.Agent when _agents.Find(m.Tenant, m.To.Id!) is not null => MessageVerdict.Ok,
                    _ => MessageVerdict.Reject("Destinatario non ammesso."),
                };
        }
    }

    private MessageVerdict CheckRecipientExists(BusMessage m) =>
        m.To.Kind == AddressKind.Agent && _agents.Find(m.Tenant, m.To.Id!) is null
            ? MessageVerdict.Reject("Destinatario sconosciuto nel tenant (ORG-8).")
            : MessageVerdict.Ok;
}
