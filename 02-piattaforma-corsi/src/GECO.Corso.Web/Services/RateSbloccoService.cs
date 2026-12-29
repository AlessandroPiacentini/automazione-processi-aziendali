using GECO.Corso.Domain;
using GECO.Corso.Domain.Entities;
using GECO.Corso.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Primitives;

namespace GECO.Corso.Web.Services;

/// <summary>
/// Pagamento a rate con sblocco progressivo: quali lezioni sono aperte a uno studente in base a quanto ha pagato.
/// Le lezioni del suo piano, tranne introduzione e webinar che restano sempre aperti, si contano in ordine (modulo, poi lezione): il totale si divide per le rate e se ne aprono tante quante dice la quota pagata, quindi già con la prima rata se ne apre qualcuna.
/// Senza un abbonamento a rate in corso con lo sblocco progressivo, non c'è nessun limite.
/// </summary>
public class RateSbloccoService(CorsoDbContext db, IMemoryCache cache)
{
    /// <summary>Moduli "Introduzione" e "Webinar": sempre aperti, fuori dal conteggio dello sblocco.</summary>
    private static readonly HashSet<string> ModuliSempreAperti = ["0", "W"];

    private sealed record Risultato(HashSet<Guid>? Consentite);

    /// <summary>Le lezioni aperte, oppure null se per questo studente non c'è nessun limite.</summary>
    public async Task<HashSet<Guid>?> LezioniConsentiteAsync(Guid studenteId, CancellationToken ct = default)
    {
        var chiave = $"rate:{studenteId:N}";
        if (cache.TryGetValue(chiave, out Risultato? hit) && hit is not null) return hit.Consentite;

        HashSet<Guid>? consentite = null;
        var ab = await db.Abbonamenti.AsNoTracking()
            .Where(a => a.StudenteId == studenteId && a.Stato == StatoAbbonamento.InCorso && a.SbloccoProgressivo)
            .OrderByDescending(a => a.CreatoIl).FirstOrDefaultAsync(ct);
        if (ab is not null)
        {
            var piano = await db.Users.AsNoTracking().Where(u => u.Id == studenteId).Select(u => (GECO.Corso.Domain.Enums.Piano?)u.Piano).FirstOrDefaultAsync(ct);
            if (piano is { } p)
            {
                var lezioni = await (from l in db.Lezioni.AsNoTracking()
                                     join m in db.Moduli.AsNoTracking() on l.ModuloId equals m.Id
                                     where l.Pubblicata && l.PianoMinimo <= p
                                     orderby m.Ordine, l.Ordine
                                     select new { l.Id, m.Codice }).ToListAsync(ct);
                // introduzione e webinar sono sempre aperti e non entrano nel conto: lo sblocco a rate riguarda il corso vero
                var libere = lezioni.Where(x => ModuliSempreAperti.Contains(x.Codice)).Select(x => x.Id).ToList();
                var a_rate = lezioni.Where(x => !ModuliSempreAperti.Contains(x.Codice)).Select(x => x.Id).ToList();
                // totale delle lezioni a rate diviso per le rate: ogni rata apre la sua parte, in ordine, e già la prima ne apre qualcuna
                var quante = AccessPolicy.UnitaSbloccate(a_rate.Count, ab.AnticipoCentesimi, ab.RataCentesimi, ab.RatePagate, ab.RateTotali);
                consentite = libere.Concat(a_rate.Take(quante)).ToHashSet();
            }
        }

        cache.Set(chiave, new Risultato(consentite), new MemoryCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(30),
            ExpirationTokens = { LessonAccessService.TokenInvalidazione() },
        });
        return consentite;
    }
}
