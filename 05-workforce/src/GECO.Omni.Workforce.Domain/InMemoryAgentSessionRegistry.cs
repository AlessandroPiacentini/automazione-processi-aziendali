using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace GECO.Omni.Workforce.Domain;

/// <summary>
/// <see cref="IAgentSessionRegistry"/> in memoria, sicuro fra thread: basta per un nodo, dove Runner, endpoint degli hook e
/// API del bus condividono il processo (ADR-010). Una sessione già registrata non si riassegna, e due sessioni non
/// condividono un token: sono errori del chiamante, non casi da risolvere in silenzio.
/// </summary>
public sealed class InMemoryAgentSessionRegistry : IAgentSessionRegistry
{
    private readonly object _gate = new();
    private readonly Dictionary<Guid, AgentSession> _sessions = new();
    private readonly Dictionary<string, Guid> _byToken = new(StringComparer.Ordinal);

    /// <summary>Genera un token di turno: 256 bit casuali, in base64url.</summary>
    public static string NewBusToken() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">La sessione o il token sono già registrati.</exception>
    public void Register(AgentSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (session.SessionId == Guid.Empty)
            throw new ArgumentException("Id di sessione vuoto.", nameof(session));
        if (string.IsNullOrWhiteSpace(session.BusToken) || session.BusToken.Length < 32)
            throw new ArgumentException("Token di turno mancante o troppo corto.", nameof(session));

        lock (_gate)
        {
            if (_sessions.TryGetValue(session.SessionId, out var current))
                throw new InvalidOperationException($"La sessione {session.SessionId} è già registrata a {current.Identity.AgentId}@{current.Identity.TenantId}.");
            if (_byToken.ContainsKey(session.BusToken))
                throw new InvalidOperationException("Token di turno già in uso.");
            _sessions[session.SessionId] = session;
            _byToken[session.BusToken] = session.SessionId;
        }
    }

    /// <inheritdoc />
    public void Unregister(Guid sessionId)
    {
        lock (_gate)
        {
            if (_sessions.Remove(sessionId, out var removed))
                _byToken.Remove(removed.BusToken);
        }
    }

    /// <inheritdoc />
    public void MarkExternal(Guid sessionId)
    {
        lock (_gate)
        {
            if (_sessions.TryGetValue(sessionId, out var s) && s.Trust != TrustLevel.ExternalSanitized)
                _sessions[sessionId] = s with { Trust = TrustLevel.ExternalSanitized };
        }
    }

    /// <inheritdoc />
    public AgentSession? Resolve(Guid sessionId)
    {
        lock (_gate)
            return _sessions.GetValueOrDefault(sessionId);
    }

    /// <inheritdoc />
    public AgentSession? ResolveByToken(string? busToken)
    {
        if (string.IsNullOrEmpty(busToken))
            return null;
        lock (_gate)
        {
            // Confronto a tempo costante sul token: un dizionario con chiave stringa confronta in tempo variabile.
            var candidate = Encoding.UTF8.GetBytes(busToken);
            foreach (var (token, id) in _byToken)
            {
                if (CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(token), candidate))
                    return _sessions[id];
            }
            return null;
        }
    }
}
