namespace GECO.Omni.Abstractions;

/// <summary>
/// Decisione presa dalla strategia di approvazione per una richiesta di esecuzione tool.
/// </summary>
public enum ToolApprovalDecision
{
    /// <summary>L'esecuzione è approvata: il tool viene eseguito immediatamente.</summary>
    Approved,

    /// <summary>L'esecuzione è negata: il tool non viene eseguito.</summary>
    Denied,

    /// <summary>
    /// L'approvazione richiede intervento umano asincrono.
    /// L'orchestratore sospende il run, persiste lo stato e termina pulitamente.
    /// L'esecuzione riprende chiamando <c>ResumeStreamingAsync</c> con il resume token.
    /// </summary>
    Suspend,
}

/// <summary>
/// Strategia per la gestione del ciclo di approvazione/esecuzione dei tool.
/// Risolve il disaccoppiamento architetturale tra ambienti server-side (auto-approve)
/// e ambienti desktop interattivi (richiesta esplicita di conferma utente).
/// <para>
/// In un contesto server/enterprise, l'implementazione restituisce sempre <c>Approved</c>.
/// In un contesto desktop (WPF, WinUI), l'implementazione mostra un dialogo e attende
/// la risposta dell'utente prima di procedere.
/// In scenari durable, può restituire <c>Suspend</c> per demandare l'approvazione a un
/// flusso asincrono esterno (webhook, notifica push, e-mail).
/// </para>
/// </summary>
public interface IToolExecutionStrategy
{
    /// <summary>
    /// Richiede l'approvazione per eseguire il tool specificato con gli argomenti forniti.
    /// </summary>
    /// <param name="toolName">Il nome del tool che sta per essere eseguito.</param>
    /// <param name="argumentsJson">Gli argomenti in formato JSON serializzato.</param>
    /// <param name="ct">Token di cancellazione (es. timeout o chiusura applicazione).</param>
    /// <returns>
    /// <see cref="ToolApprovalDecision.Approved"/> se l'esecuzione è approvata;
    /// <see cref="ToolApprovalDecision.Denied"/> se negata;
    /// <see cref="ToolApprovalDecision.Suspend"/> se richiede approvazione asincrona.
    /// </returns>
    Task<ToolApprovalDecision> RequestApprovalAsync(string toolName, string argumentsJson, CancellationToken ct = default);
}
