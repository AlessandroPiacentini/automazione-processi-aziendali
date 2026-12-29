namespace GECO.Omni.Cqs;

/// <summary>Assembla il fascicolo di una pratica nel formato della coda di destinazione (FASE 7 del piano).</summary>
public interface IFascicoloBuilder
{
    /// <summary>Genera il fascicolo per la pratica, a partire dai campi estratti e dall'esito delle verifiche.</summary>
    Task<FascicoloResult> GeneraAsync(Pratica pratica, CancellationToken ct = default);
}
