using System.Text.Json;
using System.Text.Json.Serialization;

namespace GECO.Omni.Workforce;

/// <summary>Un evento di un turno di lavoro (<see cref="IAgentRuntime.RunAsync"/>).</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "$t")]
[JsonDerivedType(typeof(AgentSessionStarted), "session")]
[JsonDerivedType(typeof(AgentTextProduced), "text")]
[JsonDerivedType(typeof(AgentToolCallRequested), "tool_call")]
[JsonDerivedType(typeof(AgentToolCallCompleted), "tool_done")]
[JsonDerivedType(typeof(AgentUsageObserved), "usage")]
[JsonDerivedType(typeof(PlanUsageObserved), "plan")]
[JsonDerivedType(typeof(AgentRunCompleted), "completed")]
public abstract record AgentRunEvent;

/// <summary>La sessione è partita con questa configurazione effettiva: il Runner la confronta con il manifest.</summary>
/// <param name="SessionId">Id della sessione secondo il runtime.</param>
/// <param name="Model">Modello effettivo.</param>
/// <param name="Tools">Tool caricati (built-in e MCP).</param>
/// <param name="McpServers">Server MCP caricati.</param>
public sealed record AgentSessionStarted(string? SessionId, string? Model, IReadOnlyList<string> Tools, IReadOnlyList<string> McpServers) : AgentRunEvent;

/// <summary>Testo prodotto dall'agente.</summary>
/// <param name="Text">Il testo.</param>
public sealed record AgentTextProduced(string Text) : AgentRunEvent;

/// <summary>L'agente ha chiesto di eseguire un tool (la decisione la prende la policy, non questo evento).</summary>
/// <param name="ToolUseId">Id della chiamata.</param>
/// <param name="ToolName">Nome del tool.</param>
/// <param name="Input">Argomenti, come li ha scritti il modello (non fidati).</param>
public sealed record AgentToolCallRequested(string ToolUseId, string ToolName, JsonElement Input) : AgentRunEvent;

/// <summary>Esito di una chiamata a un tool.</summary>
/// <param name="ToolUseId">Id della chiamata.</param>
/// <param name="IsError">Vero se il tool ha fallito o è stato bloccato.</param>
/// <param name="Summary">Inizio del contenuto restituito, per diagnostica.</param>
public sealed record AgentToolCallCompleted(string ToolUseId, bool IsError, string Summary) : AgentRunEvent;

/// <summary>
/// I token di un messaggio dell'assistente, mentre il turno è ancora in corso: serve a fermarlo se supera il budget, senza aspettare l'esito finale.
/// Un messaggio può comparire più volte (un evento per blocco): chi somma deve contare una volta sola per <paramref name="MessageId"/>.
/// </summary>
/// <param name="MessageId">Id del messaggio secondo il runtime.</param>
/// <param name="Usage">Token del messaggio (per un messaggio ripetuto, l'ultima lettura è la più completa).</param>
public sealed record AgentUsageObserved(string? MessageId, TokenUsage Usage) : AgentRunEvent;

/// <summary>Utilizzo osservato del piano dell'account (finestre di limite), quando il runtime lo espone.</summary>
/// <param name="Windows">Le finestre osservate.</param>
public sealed record PlanUsageObserved(IReadOnlyList<PlanUsageWindow> Windows) : AgentRunEvent;

/// <summary>Il turno è finito: sempre l'ultimo evento.</summary>
/// <param name="Result">L'esito.</param>
public sealed record AgentRunCompleted(AgentRunResult Result) : AgentRunEvent;
