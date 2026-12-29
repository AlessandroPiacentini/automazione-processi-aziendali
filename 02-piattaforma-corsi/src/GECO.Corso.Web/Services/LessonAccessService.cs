using System.Security.Claims;
using GECO.Corso.Domain;
using GECO.Corso.Domain.Enums;
using GECO.Corso.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Primitives;

namespace GECO.Corso.Web.Services;

public record AccessSnapshot(
    bool LezioneEsiste,
    Guid LezioneId,
    string Numero,
    string? CartellaHls,
    Piano PianoMinimo,
    StatoAccesso Stato,
    bool Anteprima)
{
    /// <summary>Può vedere video e allegati: regola normale, oppure anteprima dell'admin.</summary>
    public bool Consentito => LezioneEsiste && (Stato == StatoAccesso.Accessibile || Anteprima);

    public static AccessSnapshot Nessuno(Guid id) => new(false, id, "", null, Piano.Base, StatoAccesso.NonDisponibile, false);
}

/// <summary>
/// Unico punto lato server in cui si decide "questo utente vede questa lezione?".
/// Legge sempre stato e piano dal database (non dai claim del cookie) e cache 30 s per i ping e i segmenti.
/// </summary>
public class LessonAccessService(CorsoDbContext db, IMemoryCache cache, RateSbloccoService rate)
{
    private static CancellationTokenSource _epoca = new();

    /// <summary>Da chiamare dopo azioni admin su studenti o lezioni: svuota la cache.</summary>
    public static void Invalida()
    {
        var vecchia = Interlocked.Exchange(ref _epoca, new CancellationTokenSource());
        vecchia.Cancel();
    }

    /// <summary>Per le altre cache che devono svuotarsi insieme a questa (stesse azioni admin e del webhook).</summary>
    public static IChangeToken TokenInvalidazione() => new CancellationChangeToken(_epoca.Token);

    public static Guid? UserId(ClaimsPrincipal user)
        => Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    public async Task<AccessSnapshot> CheckAsync(ClaimsPrincipal user, Guid lezioneId, CancellationToken ct = default)
    {
        if (user.Identity?.IsAuthenticated != true || UserId(user) is not { } userId) return AccessSnapshot.Nessuno(lezioneId);
        var admin = user.IsInRole("Admin");
        var chiave = $"acc:{userId:N}:{lezioneId:N}:{admin}";
        if (cache.TryGetValue(chiave, out AccessSnapshot? hit) && hit is not null) return hit;

        var s = await db.Users.AsNoTracking().Where(x => x.Id == userId)
            .Select(x => new { x.Stato, x.Piano, x.SoloModuli }).FirstOrDefaultAsync(ct);
        var l = await db.Lezioni.AsNoTracking().Where(x => x.Id == lezioneId)
            .Select(x => new { x.Id, x.Numero, x.CartellaHls, x.PianoMinimo, x.Pubblicata, x.ModuloId }).FirstOrDefaultAsync(ct);

        AccessSnapshot r;
        if (s is null || l is null) r = AccessSnapshot.Nessuno(lezioneId);
        else
        {
            var concesso = await db.AccessiModuli.AsNoTracking().AnyAsync(a => a.StudenteId == userId && a.ModuloId == l.ModuloId, ct);
            var stato = AccessPolicy.Valuta(s.Stato, s.Piano, l.Pubblicata, l.PianoMinimo, false, concesso, s.SoloModuli);
            if (stato == StatoAccesso.Accessibile && !admin && !concesso)
            {
                // pagamento a rate con sblocco progressivo: la lezione è nel piano ma si apre con le prossime rate
                var consentite = await rate.LezioniConsentiteAsync(userId, ct);
                if (consentite is not null && !consentite.Contains(l.Id)) stato = StatoAccesso.InAttesaRate;
            }
            var anteprima = admin && s.Stato == StatoStudente.Attivo && stato != StatoAccesso.Accessibile;
            r = new AccessSnapshot(true, l.Id, l.Numero, l.CartellaHls, l.PianoMinimo, stato, anteprima);
        }

        cache.Set(chiave, r, new MemoryCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(30),
            ExpirationTokens = { new CancellationChangeToken(_epoca.Token) },
        });
        return r;
    }
}
