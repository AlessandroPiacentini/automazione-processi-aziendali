using System.Text.Json;
using System.Text.Json.Serialization;

namespace GECO.Omni.Workforce;

/// <summary>I tipi di comando che il control plane manda a un nodo (ADR-014).</summary>
public static class NodeCommandKinds
{
    /// <summary>Esegui un turno di un agente sul nodo (risposta: stream di eventi).</summary>
    public const string Run = "run";

    /// <summary>Annulla un turno in corso.</summary>
    public const string CancelRun = "cancel_run";

    /// <summary>Prepara il worktree di un task sul nodo.</summary>
    public const string PrepareWorkspace = "prepare_workspace";

    /// <summary>Descrivi le modifiche di un worktree.</summary>
    public const string DescribeChanges = "describe_changes";

    /// <summary>Invia un pacchetto Wake-on-LAN (il nodo è un relay sulla LAN).</summary>
    public const string Wake = "wake";
}

/// <summary>Un comando per un nodo, consegnato nella risposta della <c>poll</c>.</summary>
/// <param name="CommandId">Id del comando (la risposta lo richiama).</param>
/// <param name="Kind">Vedi <see cref="NodeCommandKinds"/>.</param>
/// <param name="Payload">Argomenti, nel formato del tipo di comando.</param>
public sealed record NodeCommandEnvelope(string CommandId, string Kind, JsonElement Payload);

/// <summary>La risposta di un nodo a un comando.</summary>
/// <param name="Ok">Riuscito.</param>
/// <param name="Error">Motivo, se fallito (mai dati del task).</param>
/// <param name="Payload">Risultato, nel formato del tipo di comando.</param>
public sealed record NodeCommandResult(bool Ok, string? Error = null, JsonElement? Payload = null);

/// <summary>Un turno da eseguire sul nodo. Contiene ciò che il Provisioner ha generato sul control plane: il nodo lo materializza nella <b>propria</b> cartella.</summary>
/// <param name="RunId">Id del turno.</param>
/// <param name="TaskId">Task a cui appartiene (il nodo lo dichiara nell'heartbeat: se lo Scheduler lo ha tolto al nodo, il turno viene interrotto).</param>
/// <param name="TenantId">Tenant.</param>
/// <param name="AgentId">Agente.</param>
/// <param name="SessionId">Sessione del runtime.</param>
/// <param name="Resume">Riprende una sessione esistente (che sta sul nodo).</param>
/// <param name="Prompt">Prompt del turno.</param>
/// <param name="Model">Modello.</param>
/// <param name="TimeoutSeconds">Tempo massimo del turno.</param>
/// <param name="BuiltInTools">Tool nativi da caricare.</param>
/// <param name="StaticAllow">Permessi statici del runtime.</param>
/// <param name="UseAccountConnectors">Carica i connettori dell'account.</param>
/// <param name="OtherMcpServers">Nomi dei server MCP oltre a <c>geco-bus</c>: la loro definizione sta nella configurazione del nodo.</param>
/// <param name="ClaudeMd">Contenuto del CLAUDE.md dell'agente.</param>
/// <param name="HookEndpoint">URL dell'hook <c>PreToolUse</c> sul control plane.</param>
/// <param name="BusEndpoint">URL dell'API del bus sul control plane.</param>
/// <param name="BusToken">Token di turno per <c>geco-bus</c> (ADR-010): scade a fine turno.</param>
/// <param name="WorkspacePath">Cartella di lavoro sul nodo (worktree), se l'agente ne ha una.</param>
public sealed record RunTurnSpec(
    string RunId,
    string? TaskId,
    string TenantId,
    string AgentId,
    Guid SessionId,
    bool Resume,
    string Prompt,
    string? Model,
    int TimeoutSeconds,
    IReadOnlyList<string> BuiltInTools,
    IReadOnlyList<string> StaticAllow,
    bool UseAccountConnectors,
    IReadOnlyList<string> OtherMcpServers,
    string ClaudeMd,
    string HookEndpoint,
    string BusEndpoint,
    string BusToken,
    string? WorkspacePath);

/// <summary>Annulla un turno.</summary>
/// <param name="RunId">Il turno.</param>
public sealed record CancelRunSpec(string RunId);

/// <summary>Prepara il worktree di un task sul nodo.</summary>
/// <param name="TenantId">Tenant.</param>
/// <param name="AgentId">Agente.</param>
/// <param name="AgentDirectory">Non usato dal nodo: il nodo usa la propria cartella dell'agente.</param>
/// <param name="RepoName">Nome logico del repository (configurazione del nodo).</param>
/// <param name="BaseRef">Riferimento di partenza.</param>
/// <param name="Thread">Thread del task (determina il worktree).</param>
public sealed record PrepareWorkspaceSpec(string TenantId, string AgentId, string? AgentDirectory, string RepoName, string BaseRef, string Thread);

/// <summary>Descrive le modifiche di un worktree.</summary>
/// <param name="Path">Cartella del worktree sul nodo.</param>
/// <param name="Branch">Ramo.</param>
/// <param name="BaseCommit">Commit di partenza.</param>
public sealed record DescribeChangesSpec(string Path, string Branch, string BaseCommit);

/// <summary>Invia un pacchetto Wake-on-LAN.</summary>
/// <param name="Mac">MAC del nodo da svegliare.</param>
/// <param name="Broadcast">Broadcast della LAN.</param>
public sealed record WakeSpec(string Mac, string? Broadcast);

/// <summary>Un gruppo di eventi di un turno, in ordine.</summary>
/// <param name="Events">Gli eventi.</param>
public sealed record RunEventBatch(IReadOnlyList<AgentRunEvent> Events);

/// <summary>Le opzioni JSON del protocollo: gli eventi del turno sono polimorfi.</summary>
public static class NodeJson
{
    /// <summary>Opzioni condivise da control plane e nodo.</summary>
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };
}
