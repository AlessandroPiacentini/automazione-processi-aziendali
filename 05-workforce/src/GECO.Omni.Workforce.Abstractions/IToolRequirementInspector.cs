using System.Text.Json;

namespace GECO.Omni.Workforce;

/// <summary>
/// Risponde a «questa tool call, per questo agente, che cosa richiederebbe?» <b>senza</b> deciderla né consumare nulla. Serve a
/// <c>request_approval</c>: non si chiede il ✅ al CEO per un'azione che l'agente non può fare, né per una che passa senza.
/// Le regole sono quelle del <see cref="IPolicyEngine"/> (una sola implementazione per entrambe).
/// </summary>
public interface IToolRequirementInspector
{
    /// <summary>Che cosa serve all'agente per eseguire il tool con quegli argomenti.</summary>
    ToolRequirement Inspect(AgentIdentity agent, string toolName, JsonElement input, TrustLevel trust);
}

/// <summary>Che cosa richiede una tool call.</summary>
/// <param name="Kind">L'esito.</param>
/// <param name="Capability">La capability a cui il tool corrisponde, se il tool è nel catalogo.</param>
/// <param name="Risk">Rischio della capability (testo: <c>basso</c>…<c>critico</c>).</param>
/// <param name="Reason">Perché, in italiano.</param>
public sealed record ToolRequirement(ToolRequirementKind Kind, string? Capability, string? Risk, string Reason);

/// <summary>Esito di <see cref="IToolRequirementInspector.Inspect"/>.</summary>
public enum ToolRequirementKind
{
    /// <summary>Non eseguibile: agente sconosciuto o fuori servizio, tool fuori catalogo, o permesso negato (il valore di default).</summary>
    NotPermitted = 0,

    /// <summary>Eseguibile solo dopo un'approvazione del CEO.</summary>
    NeedsApproval,

    /// <summary>Eseguibile senza approvazione.</summary>
    NoApprovalNeeded,
}
