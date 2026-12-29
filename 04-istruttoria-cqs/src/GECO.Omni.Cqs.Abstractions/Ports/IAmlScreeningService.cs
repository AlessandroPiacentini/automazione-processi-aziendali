namespace GECO.Omni.Cqs;

/// <summary>
/// Screening AML/PEP del cliente (FASE 4.1 del piano). <b>Stub dimostrativo</b> nel demo: confronta
/// l'anagrafica con una lista fittizia, non è un provider AML reale.
/// </summary>
public interface IAmlScreeningService
{
    /// <summary>Verifica il nominativo contro la lista di screening configurata.</summary>
    /// <param name="clienteId">Identificativo del cliente nella pratica.</param>
    /// <param name="nominativoCompleto">Nome e cognome da verificare contro la lista.</param>
    /// <param name="ct">Token di cancellazione.</param>
    Task<AmlScreeningResult> VerificaAsync(string clienteId, string nominativoCompleto, CancellationToken ct = default);
}
