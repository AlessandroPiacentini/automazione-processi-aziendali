using System.Text.RegularExpressions;

namespace GECO.Omni.Workforce.Domain;

/// <summary>
/// Il formato degli id, lo stesso di <c>docs/workforce/schemas/agent.schema.json</c>: un id di agente è fatto di almeno due
/// segmenti separati da punti (<c>&lt;area&gt;.&lt;nome&gt;</c> o <c>cons.&lt;cliente&gt;.&lt;ruolo&gt;</c>), minuscole, cifre e trattini;
/// un tenant è un solo segmento.
/// </summary>
public static partial class Identifiers
{
    /// <summary>Vero se <paramref name="agentId"/> è un id di agente ben formato.</summary>
    public static bool IsValidAgentId(string? agentId) => agentId is not null && AgentIdPattern().IsMatch(agentId);

    /// <summary>Vero se <paramref name="tenantId"/> è un id di tenant ben formato.</summary>
    public static bool IsValidTenantId(string? tenantId) => tenantId is not null && TenantIdPattern().IsMatch(tenantId);

    /// <summary>Un'identità verificata: lancia se uno dei due id è malformato.</summary>
    /// <exception cref="ArgumentException">Id di agente o di tenant malformato.</exception>
    public static AgentIdentity Identity(string agentId, string tenantId)
    {
        if (!IsValidAgentId(agentId))
            throw new ArgumentException($"Id di agente non valido: '{agentId}'.", nameof(agentId));
        if (!IsValidTenantId(tenantId))
            throw new ArgumentException($"Id di tenant non valido: '{tenantId}'.", nameof(tenantId));
        return new AgentIdentity(agentId, tenantId);
    }

    // \z e non $: in .NET $ ammette un \n finale, e "ops.calendario\n" passerebbe.
    [GeneratedRegex(@"\A[a-z0-9]+(\.[a-z0-9-]+)+\z", RegexOptions.CultureInvariant)]
    private static partial Regex AgentIdPattern();

    [GeneratedRegex(@"\A[a-z0-9][a-z0-9-]*\z", RegexOptions.CultureInvariant)]
    private static partial Regex TenantIdPattern();
}
