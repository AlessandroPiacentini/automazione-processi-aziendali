using System.Text.Json;

namespace GECO.Omni.Workforce;

/// <summary>
/// Il punto di decisione unico (ADR-005): ogni tool call di un agente passa da qui prima di essere eseguita.
/// Default deny: ciò che non è consentito esplicitamente è negato, e un errore nel decidere è una negazione.
/// </summary>
public interface IPolicyEngine
{
    /// <summary>Decide se l'agente può eseguire la tool call.</summary>
    ValueTask<ToolCallDecision> EvaluateToolCallAsync(ToolCallRequest request, CancellationToken ct = default);
}

/// <summary>Una tool call da valutare.</summary>
/// <param name="Identity">Chi la chiede: risolta dal sistema (es. dalla sessione), mai dichiarata dall'agente.</param>
/// <param name="SessionId">Sessione in cui avviene.</param>
/// <param name="ToolName">Nome del tool.</param>
/// <param name="Input">Argomenti scritti dal modello (non fidati).</param>
/// <param name="ToolUseId">Id della chiamata, se il runtime lo dà.</param>
/// <param name="ResolvedPaths">I percorsi reali (link risolti) dei campi di tipo percorso, se chi vede il vero file system li ha allegati: servono solo a restringere.</param>
public sealed record ToolCallRequest(AgentIdentity Identity, Guid SessionId, string ToolName, JsonElement Input, string? ToolUseId, IReadOnlyDictionary<string, string>? ResolvedPaths = null);

/// <summary>La decisione su una tool call.</summary>
/// <param name="Verdict">Consenti o nega.</param>
/// <param name="Reason">Motivo leggibile, mostrato all'agente quando nega.</param>
public sealed record ToolCallDecision(ToolCallVerdict Verdict, string Reason);

/// <summary>Esito di <see cref="IPolicyEngine.EvaluateToolCallAsync"/>.</summary>
public enum ToolCallVerdict
{
    /// <summary>Negata (il valore di default).</summary>
    Deny = 0,

    /// <summary>Consentita.</summary>
    Allow = 1,
}
