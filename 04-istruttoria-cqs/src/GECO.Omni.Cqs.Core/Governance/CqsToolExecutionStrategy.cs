using GECO.Omni.Abstractions;

namespace GECO.Omni.Cqs.Core;

/// <summary>Opzioni di <see cref="CqsToolExecutionStrategy"/>.</summary>
public sealed class CqsToolExecutionStrategyOptions
{
    /// <summary>
    /// Nomi dei tool CQS bloccati incondizionatamente <b>prima</b> dell'esecuzione (FASE 5.2). Solo
    /// <c>genera_fascicolo</c> — l'ultimo step prima della proposta di delibera, mai eseguito senza
    /// approvazione umana esplicita, qualunque sia l'esito dei controlli precedenti.
    ///
    /// <b>Rivisto dopo FASE 10</b>: <c>screening_aml</c> non è più qui — <c>CqsToolExecutionStrategy.RequestApprovalAsync</c>
    /// decide <b>prima</b> di eseguire il tool, quindi non può condizionare la sospensione al suo
    /// risultato (l'esito AML si conosce solo <i>dopo</i> l'esecuzione). Uno screening_aml sempre
    /// sospeso qui bloccava ogni pratica al primo turno, anche senza alcun match — comportamento non
    /// voluto, verificato con una run reale contro OpenAI. <c>ScreeningAmlTool</c> ora decide da solo,
    /// a valle del proprio risultato, tramite <c>ToolDispatchResult.RequestsSuspension</c> (unico
    /// meccanismo che può condizionare la sospensione all'esito effettivo — vedi
    /// <c>AgentOrchestrator.DispatchWithDecisionAsync</c>, "Post-execution suspension"). Stesso
    /// principio applicato a <c>EstraiDocumentoTool</c> (campo a bassa confidence) e rimosso da qui
    /// anche <c>valuta_coerenza</c>, che deve eseguire per produrre un verdetto verificabile
    /// nell'audit trail — <c>genera_fascicolo</c> resta comunque il gate obbligatorio finale.
    /// </summary>
    public HashSet<string> ToolNamesCritici { get; init; } = ["genera_fascicolo"];
}

/// <summary>
/// Implementazione di <see cref="IToolExecutionStrategy"/> per il demo CQS (FASE 5.2): sospende il
/// run sui tool critici configurati, approva automaticamente gli altri. Nessuna dipendenza da un
/// LLM: la decisione è deterministica sul nome del tool.
/// </summary>
public sealed class CqsToolExecutionStrategy(CqsToolExecutionStrategyOptions? options = null) : IToolExecutionStrategy
{
    private readonly CqsToolExecutionStrategyOptions _options = options ?? new CqsToolExecutionStrategyOptions();

    /// <inheritdoc/>
    public Task<ToolApprovalDecision> RequestApprovalAsync(string toolName, string argumentsJson, CancellationToken ct = default)
    {
        var decisione = _options.ToolNamesCritici.Contains(toolName)
            ? ToolApprovalDecision.Suspend
            : ToolApprovalDecision.Approved;

        return Task.FromResult(decisione);
    }
}
