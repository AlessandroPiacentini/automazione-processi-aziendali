using System.Text.RegularExpressions;

namespace GECO.Omni.Judge.Core.Security;

/// <summary>
/// Sostituisce con <see cref="Placeholder"/> i pattern di segreti nel contenuto testuale di
/// un'evidenza: api key, bearer token, connection string (password/pwd). Riuso concettuale di
/// <c>SecretScrubber</c> (Mcp.Server.Security) — implementazione propria per non introdurre una
/// dipendenza incrociata tra subsistemi, e adattata a testo libero invece che a JSON strutturato.
/// Estendibile con pattern aggiuntivi via <see cref="JudgeCoreOptions.AdditionalScrubPatterns"/>.
/// </summary>
internal sealed partial class EvidenceScrubber
{
    /// <summary>Segnaposto che sostituisce ogni match.</summary>
    public const string Placeholder = "[REDACTED]";

    private readonly IReadOnlyList<Regex> _patterns;

    public EvidenceScrubber(IEnumerable<string>? additionalPatterns = null)
    {
        Regex[] basePatterns = [ApiKeyPattern(), BearerTokenPattern(), ConnectionStringPattern()];
        var extra = (additionalPatterns ?? [])
            .Select(pattern => new Regex(pattern, RegexOptions.Compiled, TimeSpan.FromMilliseconds(50)));

        _patterns = [.. basePatterns, .. extra];
    }

    /// <summary>Restituisce <paramref name="content"/> con ogni pattern di segreto sostituito da <see cref="Placeholder"/>.</summary>
    public string Scrub(string content)
    {
        foreach (var pattern in _patterns)
            content = pattern.Replace(content, Placeholder);

        return content;
    }

    [GeneratedRegex(@"(?i)\bapi[-_]?key\s*[:=]\s*\S+", RegexOptions.None, 50)]
    private static partial Regex ApiKeyPattern();

    [GeneratedRegex(@"(?i)\bBearer\s+\S+", RegexOptions.None, 50)]
    private static partial Regex BearerTokenPattern();

    [GeneratedRegex(@"(?i)\b(?:password|pwd)\s*=\s*[^;""'\s]+", RegexOptions.None, 50)]
    private static partial Regex ConnectionStringPattern();
}
