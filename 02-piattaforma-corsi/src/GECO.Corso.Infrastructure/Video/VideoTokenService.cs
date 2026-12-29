using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace GECO.Corso.Infrastructure.Video;

public record VideoTokenData(Guid StudenteId, Guid LezioneId, DateTime ScadeIl);

/// <summary>
/// Token firmato HMAC-SHA256: base64url(studente|lezione|scadenzaUnix) + "." + base64url(firma).
/// Si emette solo DOPO il controllo di login e piano; ogni richiesta video lo ri-verifica.
/// </summary>
public class VideoTokenService
{
    private readonly byte[] _key;
    private readonly TimeSpan _lifetime;
    private readonly TimeProvider _time;

    public VideoTokenService(IOptions<VideoTokenOptions> options, TimeProvider time)
    {
        var o = options.Value;
        _key = Encoding.UTF8.GetBytes(o.Key);
        if (_key.Length < 32)
            throw new InvalidOperationException("VIDEO_TOKEN_KEY deve essere lunga almeno 32 caratteri.");
        _lifetime = o.Lifetime;
        _time = time;
    }

    public string Create(Guid studenteId, Guid lezioneId)
    {
        var scadenza = _time.GetUtcNow().Add(_lifetime).ToUnixTimeSeconds();
        var payload = Encoding.UTF8.GetBytes($"{studenteId:N}|{lezioneId:N}|{scadenza}");
        return Base64Url(payload) + "." + Base64Url(Sign(payload));
    }

    public bool TryValidate(string? token, out VideoTokenData data)
    {
        data = default!;
        if (string.IsNullOrEmpty(token) || token.Length > 300) return false;
        var parts = token.Split('.');
        if (parts.Length != 2) return false;

        byte[] payload, firma;
        try { payload = FromBase64Url(parts[0]); firma = FromBase64Url(parts[1]); }
        catch (FormatException) { return false; }

        if (!CryptographicOperations.FixedTimeEquals(Sign(payload), firma)) return false;

        var campi = Encoding.UTF8.GetString(payload).Split('|');
        if (campi.Length != 3
            || !Guid.TryParseExact(campi[0], "N", out var studente)
            || !Guid.TryParseExact(campi[1], "N", out var lezione)
            || !long.TryParse(campi[2], out var exp)) return false;

        var scade = DateTimeOffset.FromUnixTimeSeconds(exp);
        if (scade <= _time.GetUtcNow()) return false;

        data = new VideoTokenData(studente, lezione, scade.UtcDateTime);
        return true;
    }

    private byte[] Sign(byte[] payload) => HMACSHA256.HashData(_key, payload);

    private static string Base64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] FromBase64Url(string s)
    {
        s = s.Replace('-', '+').Replace('_', '/');
        s = s.PadRight(s.Length + (4 - s.Length % 4) % 4, '=');
        return Convert.FromBase64String(s);
    }
}
