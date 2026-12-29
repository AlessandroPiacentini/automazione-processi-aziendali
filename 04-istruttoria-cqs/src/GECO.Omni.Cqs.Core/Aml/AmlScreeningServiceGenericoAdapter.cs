namespace GECO.Omni.Cqs.Core;

/// <summary>
/// Adatta <see cref="IAmlScreeningService"/> (dominio cablato) alla porta generica
/// <see cref="GECO.Omni.Istruttoria.IAmlScreeningGenerico"/> (P3,
/// `docs/plans/istruttoria-generica-chiusura-limiti.md`) — stesso principio di
/// <see cref="QuotaCedibileCalcoloDominio"/>: <see cref="IAmlScreeningService"/> resta l'unica
/// implementazione reale (oggi <see cref="PepListAmlScreeningService"/>), cablata e generica
/// condividono lo stesso servizio, nessuna riscrittura.
/// </summary>
public sealed class AmlScreeningServiceGenericoAdapter(IAmlScreeningService servizio) : GECO.Omni.Istruttoria.IAmlScreeningGenerico
{
    /// <inheritdoc />
    public async Task<GECO.Omni.Istruttoria.EsitoScreeningAmlGenerico> VerificaAsync(string clienteId, string nominativoCompleto, CancellationToken ct = default)
    {
        var esito = await servizio.VerificaAsync(clienteId, nominativoCompleto, ct);
        return new GECO.Omni.Istruttoria.EsitoScreeningAmlGenerico(esito.Match, esito.MotivoMatch, esito.Livello.ToString());
    }
}
