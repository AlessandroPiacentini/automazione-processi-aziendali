namespace GECO.Omni.Cqs;

/// <summary>
/// Verifica di merito/SIC (FASE 4.2 del piano). <b>Placeholder</b>: nessuna integrazione CRIF/SIC
/// reale nel demo — punto di integrazione futura per un provider reale (CRIF/EURISC, Experian, CTC).
/// </summary>
public interface ISicLookup
{
    /// <summary>Verifica il codice fiscale presso il sistema di informazioni creditizie.</summary>
    Task<SicLookupResult> VerificaAsync(string codiceFiscale, CancellationToken ct = default);
}
