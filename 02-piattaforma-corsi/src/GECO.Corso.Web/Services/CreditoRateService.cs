using GECO.Corso.Domain;
using GECO.Corso.Domain.Entities;
using GECO.Corso.Domain.Enums;
using GECO.Corso.Infrastructure.Persistence;
using GECO.Corso.Web.Billing;
using Microsoft.EntityFrameworkCore;

namespace GECO.Corso.Web.Services;

/// <summary>
/// Chi sta pagando a rate (membership o altro piano a rate) e vuole passare a un piano superiore non perde quello che ha già versato:
/// il prezzo del piano nuovo viene scalato delle rate già pagate. Il resto lo paga in una volta e l'abbonamento a rate si chiude.
/// </summary>
public class CreditoRateService(CorsoDbContext db)
{
    public record Credito(long Pagato, string SubscriptionId);

    public async Task<Credito?> DiAsync(Guid studenteId, CancellationToken ct = default)
    {
        var ab = await db.Abbonamenti.AsNoTracking()
            .Where(a => a.StudenteId == studenteId && a.Stato == StatoAbbonamento.InCorso)
            .OrderByDescending(a => a.CreatoIl).FirstOrDefaultAsync(ct);
        return ab is null ? null : new Credito(AccessPolicy.PagatoFinora(ab.AnticipoCentesimi, ab.RataCentesimi, ab.RatePagate), ab.StripeSubscriptionId);
    }

    /// <summary>Il listino per questo studente: se sta pagando a rate, il suo piano «vale» quanto ha già pagato.</summary>
    public async Task<Listino?> ListinoAsync(Listino? listino, Guid studenteId, Piano attuale, CancellationToken ct = default)
        => listino is not null && await DiAsync(studenteId, ct) is { } c ? listino.ConCredito(attuale, c.Pagato) : listino;
}
