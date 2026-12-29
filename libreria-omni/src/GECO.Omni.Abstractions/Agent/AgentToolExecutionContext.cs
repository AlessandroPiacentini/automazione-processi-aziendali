namespace GECO.Omni.Abstractions;

/// <summary>
/// Contesto ambientale (<see cref="AsyncLocal{T}"/>) del profilo che sta eseguendo il tool
/// corrente, disponibile durante <see cref="IAgentTool.ExecuteAsync"/>. Nessun tool riceve oggi
/// informazioni sul proprio profilo chiamante (<see cref="AiToolCall"/> porta solo
/// CallId/FunctionName/ArgumentsJson) — un tool che ha bisogno di sapere "quali altri tool ha il
/// mio stesso profilo" (es. per validare un'attenuazione di privilegi verso un sub-agente, T-03.2.1)
/// non può fidarsi di un valore fornito dall'LLM negli argomenti del tool — stessa ragione per cui
/// <c>TenantId</c> non deve mai arrivare da lì (Confused Deputy) — deve leggerlo da qui.
/// <para>
/// Impostato da <c>AgentOrchestrator</c> (GECO.Omni.Core) subito prima di ogni chiamata a
/// <c>ExecuteAsync</c>; <see langword="null"/> se il tool viene invocato al di fuori di un run
/// dell'orchestratore (es. test unitari diretti — in quel caso un tool che dipende da questo
/// contesto per una decisione di sicurezza deve fallire in modo esplicito, non presumere permessi).
/// </para>
/// </summary>
public static class AgentToolExecutionContext
{
    private static readonly AsyncLocal<AgentToolExecutionScope?> _current = new();

    /// <summary>Scope del profilo che sta eseguendo il tool corrente, se invocato dall'interno di <c>AgentOrchestrator</c>.</summary>
    public static AgentToolExecutionScope? Current => _current.Value;

    /// <summary>
    /// Imposta lo scope corrente per la durata del blocco (fino a <see cref="IDisposable.Dispose"/>).
    /// Chiamato da <c>AgentOrchestrator</c> immediatamente prima di ogni <c>tool.ExecuteAsync</c>.
    /// </summary>
    public static IDisposable Enter(AgentToolExecutionScope scope)
    {
        var previous = _current.Value;
        _current.Value = scope;
        return new Restorer(previous);
    }

    private sealed class Restorer(AgentToolExecutionScope? previous) : IDisposable
    {
        public void Dispose() => _current.Value = previous;
    }
}

/// <summary>Informazioni sul profilo che sta eseguendo il tool corrente.</summary>
/// <param name="ProfileName">Nome del profilo (<c>AgentProfile.Name</c>).</param>
/// <param name="ToolNames">Nomi di tutti i tool disponibili in questo profilo — la base per validare "tools richiesti ⊆ tools del profilo chiamante".</param>
/// <param name="UntrustedContentTainted">
/// True quando, in un turno precedente di questo stesso run, un tool ha restituito contenuto
/// marcato non fidato (<see cref="ToolCallLogEntry.ProducedUntrustedContent"/>) — segnale di
/// provenienza per il tool-firewall (T-08.2.1): un'azione valutata mentre questo flag è true può
/// essere stata "suggerita" dal contenuto letto, non richiesta esplicitamente dall'utente. Impostato
/// esclusivamente da <c>AgentOrchestrator</c> a partire dal log delle tool call già eseguite in
/// questo run — mai da un argomento del tool o dal prompt (altrimenti sarebbe bypassabile).
/// Default <see langword="false"/> quando lo scope è costruito fuori da un run dell'orchestratore
/// (es. test diretti): nessun contenuto è mai stato letto, quindi non c'è nulla da "tingere".
/// </param>
/// <param name="Token">
/// Il <see cref="CapabilityToken"/> con cui il profilo corrente è stato spawnato/delegato
/// (T-08.2.2) — <see langword="null"/> per un run non delegato (profilo radice/avviato
/// dall'utente, che non ha bisogno di un token). Impostato da <c>AgentOrchestrator</c> a partire
/// da <c>AgentProfile.Token</c>, mai da un argomento del tool: un tool come <c>spawn_agent</c> lo
/// legge qui per sapere "sotto quale token sto operando" quando ne attenua uno per un figlio.
/// </param>
public sealed record AgentToolExecutionScope(
    string ProfileName,
    IReadOnlyCollection<string> ToolNames,
    bool UntrustedContentTainted = false,
    CapabilityToken? Token = null);
