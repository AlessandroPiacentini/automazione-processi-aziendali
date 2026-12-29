namespace GECO.Omni.Abstractions;

/// <summary>
/// Tipo base per gli eventi emessi da un orchestratore agentico in streaming.
/// I consumatori fanno pattern-match sui tipi concreti per gestire ciascun evento.
/// </summary>
public abstract record AgentEvent;

/// <summary>Un nuovo turno del ciclo agentico è iniziato.</summary>
public record TurnStarted(int TurnNumber, int MaxTurns) : AgentEvent;

/// <summary>Una chiamata tool sta per essere eseguita.</summary>
public record ToolCallDispatched(string ToolName, string ArgsJson) : AgentEvent;

/// <summary>Una chiamata tool è stata completata.</summary>
public record ToolCallCompleted(string ToolName, ToolDispatchResult Result) : AgentEvent;

/// <summary>Un frammento di testo dal modello (modalità streaming).</summary>
public record TextDelta(string Chunk) : AgentEvent;

/// <summary>Un agente figlio (subordinato) è stato avviato via delegation.</summary>
public record ChildAgentStarted(string ProfileName, string Task) : AgentEvent;

/// <summary>Un agente figlio ha completato il proprio lavoro.</summary>
public record ChildAgentCompleted(string ProfileName, AgentRunResult Result) : AgentEvent;

/// <summary>Il run dell'orchestratore è completato (evento finale).</summary>
public record RunCompleted(AgentRunResult FinalResult) : AgentEvent;

/// <summary>Il run dell'orchestratore è fallito con un errore.</summary>
public record RunError(string Message, AgentRunStatus Status, string? LastResponseId = null) : AgentEvent;

/// <summary>
/// Il run è stato sospeso in attesa di approvazione umana asincrona.
/// Usare <see cref="ResumeToken"/> per riprendere il run tramite <c>ResumeStreamingAsync</c>.
/// </summary>
public record RunSuspended(string ResumeToken, string Reason, string? LastResponseId = null) : AgentEvent;

/// <summary>Aggiornamento costo/token per il run corrente, emesso prima di RunCompleted/RunSuspended.</summary>
public sealed record RunCostUpdate(
    int PromptTokens,
    int CompletionTokens,
    decimal CostUsd,
    string Model,
    string Provider) : AgentEvent;
