using GECO.Corso.Domain.Entities;
using GECO.Corso.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GECO.Corso.Web.Services;

public record ResiduoRate(Abbonamento Abbonamento, int RateResidue, long ImportoCentesimi);

/// <summary>Quanto manca da pagare a chi ha un piano a rate in corso. Il residuo lo calcola sempre il server dai dati veri, mai dal link.</summary>
public class SaldoService(CorsoDbContext db)
{
    public async Task<ResiduoRate?> PerStudenteAsync(Guid studenteId, CancellationToken ct = default)
        => Calcola(await db.Abbonamenti.AsNoTracking()
            .Where(a => a.StudenteId == studenteId && a.Stato == StatoAbbonamento.InCorso)
            .OrderByDescending(a => a.CreatoIl).FirstOrDefaultAsync(ct));

    public async Task<ResiduoRate?> PerAbbonamentoAsync(string subscriptionId, CancellationToken ct = default)
        => Calcola(await db.Abbonamenti.AsNoTracking().FirstOrDefaultAsync(a => a.StripeSubscriptionId == subscriptionId, ct));

    private static ResiduoRate? Calcola(Abbonamento? ab)
    {
        if (ab is null || ab.Stato != StatoAbbonamento.InCorso) return null;
        var residue = ab.RateTotali - ab.RatePagate;
        return residue <= 0 ? null : new ResiduoRate(ab, residue, ab.RataCentesimi * residue);   // l'anticipo è già stato pagato all'inizio
    }
}
