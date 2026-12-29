using System.Security.Cryptography;
using System.Text;
using GECO.Omni.Abstractions;

namespace GECO.Omni.Core;

/// <summary>
/// Implementazione di default di <see cref="ICapabilityTokenService"/> (T-08.2.2): catena
/// HMAC-SHA256 in stile macaroon, chiave radice generata una volta per processo (nessun KMS/store
/// esterno in questa versione — coerente con l'ambito del task, che chiede token "firmati/
/// verificabili" all'interno dello stesso processo, non una PKI distribuita). La chiave non è mai
/// esposta tramite <see cref="CapabilityToken"/>: solo la firma finale (esadecimale) lo è.
/// </summary>
public sealed class CapabilityTokenService : ICapabilityTokenService
{
    private readonly byte[] _rootKey;
    private readonly TimeProvider _time;

    /// <summary>Genera una chiave radice casuale di 256 bit, valida per la vita del processo. <paramref name="time"/>: l'orologio della scadenza (default: quello di sistema).</summary>
    public CapabilityTokenService(TimeProvider? time = null) : this(RandomNumberGenerator.GetBytes(32), time)
    {
    }

    /// <summary>Costruttore con chiave esplicita — usato dai test per verificare deterministicamente la catena HMAC.</summary>
    internal CapabilityTokenService(byte[] rootKey, TimeProvider? time = null)
    {
        _rootKey = rootKey;
        _time = time ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public CapabilityToken IssueRoot(IReadOnlySet<string> allowedTools, TimeSpan ttl, int maxDepth)
    {
        var tools = Normalize(allowedTools);
        var expiresAt = _time.GetUtcNow().Add(ttl);
        var caveat = FormatCaveat(tools, expiresAt, maxDepth);
        var signature = ComputeMac(_rootKey, caveat);

        return new CapabilityToken(tools, expiresAt, maxDepth, [caveat], signature);
    }

    /// <inheritdoc />
    public CapabilityToken Attenuate(
        CapabilityToken parent, IReadOnlySet<string> requestedTools, TimeSpan requestedTtl, int requestedMaxDepth)
    {
        ArgumentNullException.ThrowIfNull(parent);

        var tools = Normalize(requestedTools);
        tools.IntersectWith(parent.AllowedTools); // mai più permissivo del padre, indipendentemente da cosa è stato richiesto
        var expiresAt = Earliest(_time.GetUtcNow().Add(requestedTtl), parent.ExpiresAt);
        var maxDepth = Math.Min(requestedMaxDepth, parent.MaxDepth);

        var caveat = FormatCaveat(tools, expiresAt, maxDepth);
        var signature = ComputeMac(Convert.FromHexString(parent.Signature), caveat);
        var caveats = new List<string>(parent.Caveats) { caveat };

        return new CapabilityToken(tools, expiresAt, maxDepth, caveats, signature);
    }

    /// <inheritdoc />
    public bool VerifySignature(CapabilityToken token)
    {
        ArgumentNullException.ThrowIfNull(token);
        if (token.Caveats.Count == 0)
            return false;

        // I campi strutturati (AllowedTools/ExpiresAt/MaxDepth) sono solo una proiezione comoda
        // dell'ULTIMO caveat della catena, non una fonte di verità indipendente: senza questo
        // controllo, `token with { AllowedTools = ... }` cambierebbe i privilegi effettivi senza
        // toccare Caveats/Signature, aggirando del tutto la verifica crittografica sottostante.
        var expectedLastCaveat = FormatCaveat(token.AllowedTools, token.ExpiresAt, token.MaxDepth);
        if (!string.Equals(token.Caveats[^1], expectedLastCaveat, StringComparison.Ordinal))
            return false;

        var running = _rootKey;
        foreach (var caveat in token.Caveats)
            running = HMACSHA256.HashData(running, Encoding.UTF8.GetBytes(caveat));

        byte[] expected;
        try { expected = Convert.FromHexString(token.Signature); }
        catch (FormatException) { return false; }

        return CryptographicOperations.FixedTimeEquals(running, expected);
    }

    /// <inheritdoc />
    public bool IsExpired(CapabilityToken token) => _time.GetUtcNow() >= token.ExpiresAt;

    /// <inheritdoc />
    public bool Authorizes(CapabilityToken token, string toolName) =>
        VerifySignature(token) && !IsExpired(token) && token.AllowedTools.Contains(toolName);

    private static string ComputeMac(byte[] key, string caveat) =>
        Convert.ToHexString(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(caveat)));

    private static HashSet<string> Normalize(IReadOnlySet<string> tools) =>
        new(tools, StringComparer.OrdinalIgnoreCase);

    private static string FormatCaveat(IReadOnlySet<string> tools, DateTimeOffset expiresAt, int maxDepth) =>
        $"tools={string.Join(',', tools.OrderBy(t => t, StringComparer.Ordinal))}|expires={expiresAt:O}|maxDepth={maxDepth}";

    private static DateTimeOffset Earliest(DateTimeOffset a, DateTimeOffset b) => a < b ? a : b;
}
