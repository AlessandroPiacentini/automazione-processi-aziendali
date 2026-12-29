using System.Security.Claims;
using GECO.Corso.Domain;
using GECO.Corso.Domain.Entities;
using GECO.Corso.Domain.Enums;
using GECO.Corso.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GECO.Corso.Web.Services;

public enum StatoTest { NonDisponibile, LezioneDaCompletare, Pronto }

/// <summary>Test di fine lezione: si fa quando la lezione è completata, si corregge sul server, si può ripetere.</summary>
public class TestService(CorsoDbContext db, LessonAccessService access, TimeProvider time)
{
    public async Task<StatoTest> StatoAsync(ClaimsPrincipal user, Guid lezioneId, CancellationToken ct = default)
    {
        if (LessonAccessService.UserId(user) is not { } id) return StatoTest.NonDisponibile;
        var acc = await access.CheckAsync(user, lezioneId, ct);
        if (acc.Stato != StatoAccesso.Accessibile || !await db.Domande.AnyAsync(d => d.LezioneId == lezioneId, ct)) return StatoTest.NonDisponibile;
        return await db.Avanzamenti.AnyAsync(a => a.StudenteId == id && a.LezioneId == lezioneId && a.CompletataIl != null, ct)
            ? StatoTest.Pronto : StatoTest.LezioneDaCompletare;
    }

    public Task<List<DomandaTest>> DomandeAsync(Guid lezioneId, CancellationToken ct = default)
        => db.Domande.AsNoTracking().Where(d => d.LezioneId == lezioneId).OrderBy(d => d.Ordine).ToListAsync(ct);

    /// <summary>Corregge e salva. Le risposte mancanti contano come sbagliate. Null se il test non si può fare.</summary>
    public async Task<ProvaTest?> ConsegnaAsync(ClaimsPrincipal user, Guid lezioneId, IReadOnlyDictionary<Guid, int> scelte, CancellationToken ct = default)
    {
        if (await StatoAsync(user, lezioneId, ct) != StatoTest.Pronto) return null;
        var risposte = (await DomandeAsync(lezioneId, ct)).Select(d => new RispostaData(d.Testo, d.Opzioni, d.Corretta,
            scelte.TryGetValue(d.Id, out var s) && s >= 0 && s < d.Opzioni.Count ? s : null, d.Spiegazione)).ToList();
        var prova = new ProvaTest
        {
            StudenteId = LessonAccessService.UserId(user)!.Value,
            LezioneId = lezioneId,
            SvoltaIl = time.GetUtcNow().UtcDateTime,
            Giuste = risposte.Count(r => r.Giusta),
            Totale = risposte.Count,
            Risposte = risposte,
        };
        db.ProveTest.Add(prova);
        db.Eventi.Add(Evento.Create(TipoEvento.TestSvolto, prova.SvoltaIl, prova.StudenteId, lezioneId, $"{prova.Giuste}/{prova.Totale}"));
        await db.SaveChangesAsync(ct);
        return prova;
    }

    /// <summary>Lo storico di uno studente su una lezione, dal più recente.</summary>
    public Task<List<ProvaTest>> StoricoAsync(Guid studenteId, Guid lezioneId, CancellationToken ct = default)
        => db.ProveTest.AsNoTracking().Where(p => p.StudenteId == studenteId && p.LezioneId == lezioneId).OrderByDescending(p => p.SvoltaIl).ToListAsync(ct);
}
