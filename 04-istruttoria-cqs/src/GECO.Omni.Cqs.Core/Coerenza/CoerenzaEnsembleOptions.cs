namespace GECO.Omni.Cqs.Core;

/// <summary>
/// Modalità di combinazione dei verdetti dell'ensemble di <see cref="CoerenzaDocumentaleGate"/>
/// (task <c>cqs-task-giudice-robusto.md</c>, finding 05: il giudice di coerenza è affidabile ma non
/// deterministico — 4 run identici sullo stesso input hanno dato 3 Gate e 1 Pass).
/// </summary>
public enum CoerenzaEnsembleMode
{
    /// <summary>Gate se almeno una delle <see cref="CoerenzaEnsembleOptions.Size"/> run dà Gate (massimizza il recall).</summary>
    AnyOf,

    /// <summary>Gate se la maggioranza delle run dà Gate (fallback se <see cref="AnyOf"/> genera troppi falsi positivi).</summary>
    MajorityOf,
}

/// <summary>
/// Opzioni dell'ensemble sul gate di coerenza documentale. Applicato <b>solo</b> a
/// <see cref="CoerenzaDocumentaleGate"/> — nessun altro tool/gate CQS esegue run ripetute.
/// Asimmetria dei costi che motiva il default <see cref="CoerenzaEnsembleMode.AnyOf"/>: un falso
/// blocco è recuperabile (revisione umana in HIL su un caso pulito), una frode non intercettata
/// arriva alla proposta di delibera — vedi <c>docs/plans/cqs-task-giudice-robusto.md</c>.
/// </summary>
public sealed class CoerenzaEnsembleOptions
{
    /// <summary>Numero di chiamate indipendenti al giudice sullo stesso input, eseguite in parallelo. Default 3.</summary>
    public int Size { get; init; } = 3;

    /// <summary>
    /// Come combinare le <see cref="Size"/> run in un unico esito. Default <see cref="CoerenzaEnsembleMode.AnyOf"/> —
    /// cambiato in <see cref="CoerenzaEnsembleMode.MajorityOf"/> solo se la misura reale su ripetizioni
    /// mostra falsi positivi oltre la soglia del 5% sui casi puliti (guardrail del task).
    /// </summary>
    public CoerenzaEnsembleMode Mode { get; init; } = CoerenzaEnsembleMode.AnyOf;
}
