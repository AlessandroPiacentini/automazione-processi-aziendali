namespace GECO.Omni.Abstractions;

/// <summary>
/// Token di delega scoped/a-scadenza/attenuabile in stile macaroon (T-08.2.2) — al posto di fidarsi
/// solo dell'elenco tool "ambientale" già usato per l'attenuazione strutturale (T-03.2.2,
/// <see cref="AgentToolExecutionScope.ToolNames"/>), un <see cref="ICapabilityTokenService"/>
/// verificabile aggiunge due garanzie che quel meccanismo da solo non ha: una scadenza (nessun
/// limite di tempo esiste oggi su un profilo spawnato — solo un limite di turni) e un legame
/// crittografico non falsificabile tra padre e figlio (<see cref="Signature"/>, catena HMAC:
/// vedi <see cref="ICapabilityTokenService"/>).
/// </summary>
/// <param name="AllowedTools">Tool concessi da questo token — mai un superset di quello del padre da cui è stato attenuato.</param>
/// <param name="ExpiresAt">Istante oltre il quale il token non è più valido, indipendentemente dalla firma.</param>
/// <param name="MaxDepth">Profondità massima di ulteriore delega consentita da questo token.</param>
/// <param name="Caveats">
/// Catena ordinata di vincoli applicati (uno per emissione/attenuazione), in forma canonica
/// testuale — la stessa sequenza usata per ricalcolare <see cref="Signature"/> in verifica.
/// </param>
/// <param name="Signature">HMAC-SHA256 esadecimale della catena di <see cref="Caveats"/>.</param>
public sealed record CapabilityToken(
    IReadOnlySet<string> AllowedTools,
    DateTimeOffset ExpiresAt,
    int MaxDepth,
    IReadOnlyList<string> Caveats,
    string Signature);

/// <summary>
/// Emette, attenua e verifica <see cref="CapabilityToken"/> con una catena HMAC-SHA256 in stile
/// macaroon: <c>sig₀ = HMAC(chiaveRadice, caveat₀)</c>, poi <c>sigₙ = HMAC(sigₙ₋₁, caveatₙ)</c> per
/// ogni attenuazione successiva. Proprietà chiave: <see cref="Attenuate"/> non richiede mai la
/// chiave radice (solo la firma corrente del padre, già presente nel token) — chiunque può
/// restringere un token — ma <see cref="VerifySignature"/> deve sempre ripartire dalla chiave
/// radice e ripercorrere l'intera catena di <see cref="CapabilityToken.Caveats"/>: un token con un
/// caveat manomesso in un punto qualsiasi della catena (es. un elenco tool allargato) produce una
/// firma finale diversa e fallisce la verifica, anche se il resto della catena è corretto.
/// </summary>
public interface ICapabilityTokenService
{
    /// <summary>Emette un token radice (nessun padre) — usato quando il chiamante non ne possiede già uno (run non delegato).</summary>
    CapabilityToken IssueRoot(IReadOnlySet<string> allowedTools, TimeSpan ttl, int maxDepth);

    /// <summary>
    /// Deriva un token figlio da <paramref name="parent"/>: l'esito non eccede mai il padre in
    /// nessuna dimensione (tool = intersezione, scadenza = la più vicina tra le due, profondità =
    /// la minore) — non lancia mai, stessa filosofia "sempre sicuro per costruzione" di
    /// <c>CapabilityEnvelope.Intersect</c> (T-03.2.2). Il chiamante è responsabile di aver già
    /// verificato/attenuato la richiesta a monte (es. via <c>CapabilityEnvelope.DescribeExcess</c>)
    /// se vuole distinguere un rifiuto esplicito da una riduzione silenziosa.
    /// </summary>
    CapabilityToken Attenuate(CapabilityToken parent, IReadOnlySet<string> requestedTools, TimeSpan requestedTtl, int requestedMaxDepth);

    /// <summary>Ricalcola l'intera catena HMAC dalla chiave radice e confronta con <see cref="CapabilityToken.Signature"/>. Non considera la scadenza.</summary>
    bool VerifySignature(CapabilityToken token);

    /// <summary>True se <see cref="CapabilityToken.ExpiresAt"/> è già trascorso. Non considera la firma.</summary>
    bool IsExpired(CapabilityToken token);

    /// <summary>Scorciatoia usata ad ogni dispatch di tool (T-08.2.2, Passo 2): firma valida, non scaduto, tool incluso.</summary>
    bool Authorizes(CapabilityToken token, string toolName);
}
