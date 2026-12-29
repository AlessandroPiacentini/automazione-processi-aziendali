using GECO.Corso.Domain;
using GECO.Corso.Domain.Enums;
using GECO.Corso.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GECO.Corso.Web.Services;

public record LezioneRiga(
    Guid Id, string Numero, string Titolo, int? DurataSecondi, Piano PianoMinimo, bool Pubblicata,
    StatoAccesso Stato, bool Completata, int SecondiVisti, DateTime? UltimoTocco, string? Poster = null, bool InArrivo = false)
{
    public bool InCorso => !Completata && SecondiVisti > 0;
    /// <summary>Si vede col lucchetto: di un piano superiore oppure da sbloccare con le prossime rate.</summary>
    public bool Lucchetto => Stato is StatoAccesso.Bloccata or StatoAccesso.InAttesaRate;
}

public record ModuloVista(string Codice, string Titolo, List<LezioneRiga> Lezioni, string? Copertina = null)
{
    public int Accessibili => Lezioni.Count(l => l.Stato == StatoAccesso.Accessibile);
    public int Completate => Lezioni.Count(l => l.Stato == StatoAccesso.Accessibile && l.Completata);
    public int Percentuale => Accessibili == 0 ? 0 : (int)Math.Round(100.0 * Completate / Accessibili);
}

/// <summary>Catalogo come lo vede uno studente: solo lezioni pubblicate, quelle di piano superiore bloccate.</summary>
public class CatalogService(CorsoDbContext db, PosterService poster, RateSbloccoService rate)
{
    public async Task<List<ModuloVista>> CatalogoAsync(Guid studenteId, bool isAdmin, CancellationToken ct = default)
    {
        var s = await db.Users.AsNoTracking().Where(u => u.Id == studenteId)
            .Select(u => new { u.Piano, u.Stato, u.SoloModuli }).FirstOrDefaultAsync(ct);
        if (s is null) return [];
        var concessi = (await db.AccessiModuli.AsNoTracking().Where(a => a.StudenteId == studenteId).Select(a => a.ModuloId).ToListAsync(ct)).ToHashSet();

        var consentite = isAdmin ? null : await rate.LezioniConsentiteAsync(studenteId, ct);   // null = nessun limite di rate
        var av = await db.Avanzamenti.AsNoTracking().Where(a => a.StudenteId == studenteId).ToDictionaryAsync(a => a.LezioneId, ct);
        var moduli = await db.Moduli.AsNoTracking().Include(m => m.Lezioni).ThenInclude(l => l.Allegati).OrderBy(m => m.Ordine).ToListAsync(ct);

        var risultato = new List<ModuloVista>();
        foreach (var m in moduli)
        {
            var concesso = concessi.Contains(m.Id);
            if (s.SoloModuli && !concesso && !isAdmin) continue;   // accesso per moduli scelti: gli altri non si vedono
            var righe = new List<LezioneRiga>();
            foreach (var l in m.Lezioni.OrderBy(x => x.Ordine))
            {
                if (!l.Pubblicata && !isAdmin) continue;
                var stato = AccessPolicy.Valuta(s.Stato, s.Piano, l.Pubblicata, l.PianoMinimo, consentite is not null && !consentite.Contains(l.Id), concesso, s.SoloModuli);
                if (isAdmin && stato == StatoAccesso.NonDisponibile && s.Stato == StatoStudente.Attivo) stato = StatoAccesso.Accessibile;
                av.TryGetValue(l.Id, out var a);
                righe.Add(new LezioneRiga(l.Id, l.Numero, l.Titolo, l.DurataSecondi, l.PianoMinimo, l.Pubblicata, stato,
                    // una lezione fuori piano non conta mai come completata (può restare un avanzamento dopo un cambio di piano)
                    stato is not (StatoAccesso.Bloccata or StatoAccesso.InAttesaRate) && a?.CompletataIl is not null, a?.SecondiVisti ?? 0, a?.AggiornatoIl,
                    stato == StatoAccesso.Accessibile ? poster.Url(l.Numero, l.Cartella) : null,
                    InArrivo: !l.HaVideo && l.Allegati.Count == 0));
            }
            if (righe.Count > 0) risultato.Add(new ModuloVista(m.Codice, m.Titolo, righe,
                m.Copertina is null ? null : $"/copertina/{m.Codice}?v={m.Copertina}"));
        }
        return risultato;
    }

    /// <summary>L'ultima lezione iniziata e non finita; altrimenti la prima accessibile non completata.</summary>
    public static LezioneRiga? Riprendi(IEnumerable<ModuloVista> catalogo)
    {
        var tutte = catalogo.SelectMany(m => m.Lezioni).Where(l => l.Stato == StatoAccesso.Accessibile && !l.Completata && !l.InArrivo).ToList();
        return tutte.Where(l => l.InCorso).OrderByDescending(l => l.UltimoTocco).FirstOrDefault()
               ?? tutte.FirstOrDefault();
    }

    /// <summary>Il piano dello studente (per decidere cosa proporgli). Null per chi ha solo moduli scelti: non ha un piano.</summary>
    public Task<Piano?> PianoAsync(Guid studenteId, CancellationToken ct = default)
        => db.Users.AsNoTracking().Where(u => u.Id == studenteId && !u.SoloModuli).Select(u => (Piano?)u.Piano).FirstOrDefaultAsync(ct);

    /// <summary>Le lezioni (pubblicate) che si aprirebbero passando al piano successivo. Null se si è già al piano più alto.</summary>
    public static Sblocco? CalcolaSblocco(IEnumerable<ModuloVista> catalogo, Piano attuale)
    {
        if (attuale >= Piano.Pro) return null;
        var prossimo = (Piano)((int)attuale + 1);
        var nuove = catalogo.SelectMany(m => m.Lezioni.Select(l => (m, l)))
            .Where(x => x.l.Stato == StatoAccesso.Bloccata && x.l.PianoMinimo <= prossimo).ToList();
        return new Sblocco(prossimo, nuove.Count, nuove.Select(x => x.m.Codice).Distinct().Count(),
            nuove.Select(x => $"{x.l.Numero} {x.l.Titolo}").Take(3).ToList());
    }

    public static string Durata(int? secondi)
        => secondi is null ? "" : $"{secondi / 60}:{secondi % 60:00}";
}
