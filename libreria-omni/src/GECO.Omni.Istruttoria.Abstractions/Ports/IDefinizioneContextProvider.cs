namespace GECO.Omni.Istruttoria;

/// <summary>
/// Risolve la <see cref="DefinizioneFascicolo"/> attiva per la sessione/run corrente. Stessa
/// disciplina del <c>TenantId</c>: la
/// definizione **non** è mai un argomento del tool — un LLM potrebbe farsi passare una definizione
/// diversa da quella che l'utente ha effettivamente scelto. L'host (<c>App.IstruttoriaDemoWeb</c>,
/// Fase 6) implementa questa interfaccia leggendo la scelta dell'utente dalla sessione di caricamento.
/// </summary>
public interface IDefinizioneContextProvider
{
    /// <summary>La definizione attiva per il run corrente.</summary>
    Task<DefinizioneFascicolo> GetDefinizioneAttivaAsync(CancellationToken ct = default);

    /// <summary>
    /// Punto Policy Cliente: la
    /// policy cliente risolta per lo stesso prodotto di <see cref="GetDefinizioneAttivaAsync"/> —
    /// risolta dalla STESSA fonte, mai una seconda risoluzione indipendente (nessun rischio che i due
    /// divergano). <c>null</c> se il prodotto attivo non ha una policy risolvibile: i consumatori
    /// (<see cref="ConsolidamentoPratica"/>) ricadono sul default dichiarato, mai un valore
    /// inventato.
    /// </summary>
    Task<PolicyClienteRisolta?> GetPolicyClienteAsync(CancellationToken ct = default);
}
