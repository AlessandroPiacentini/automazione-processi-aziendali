namespace GECO.Omni.Cqs.Core;

/// <summary>
/// Implementazione placeholder di <see cref="ISicLookup"/> (FASE 4.2 del piano): nessuna
/// integrazione CRIF/SIC reale, restituisce sempre un esito fittizio favorevole con nota esplicita.
/// Punto di integrazione futura: sostituire con un adattatore verso un provider reale
/// (CRIF/EURISC, Experian, CTC).
/// </summary>
public sealed class StubSicLookup : ISicLookup
{
    /// <inheritdoc/>
    public Task<SicLookupResult> VerificaAsync(string codiceFiscale, CancellationToken ct = default) =>
        Task.FromResult(new SicLookupResult(
            EsitoPositivo: true,
            Note: "Stub dimostrativo: nessuna integrazione CRIF/SIC reale in questo demo. Verifica di merito non eseguita."));
}
