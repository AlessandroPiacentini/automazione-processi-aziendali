namespace GECO.Omni.Cqs;

/// <summary>
/// Gate di coerenza documentale (FASE 4.4 del piano, AI-as-a-judge). Aggiunto in FASE 6 — omesso in
/// FASE 4 perché il piano non prevedeva esplicitamente un port per questo componente, ma
/// <c>Cqs.Tools</c> deve restare ports-only (nessuna dipendenza da <c>Cqs.Core</c>, stesso principio
/// di <c>Judge.Tools</c>), quindi il tool <c>valuta_coerenza</c> ha bisogno di un'interfaccia.
/// </summary>
public interface ICoerenzaDocumentaleGate
{
    /// <summary>Valuta la coerenza documentale della pratica tramite AI-as-a-judge.</summary>
    Task<CoerenzaResult> ValutaAsync(Pratica pratica, CancellationToken ct = default);
}
