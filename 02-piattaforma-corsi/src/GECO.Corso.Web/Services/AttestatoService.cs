using System.Security.Cryptography;
using GECO.Corso.Domain.Entities;
using GECO.Corso.Domain.Enums;
using GECO.Corso.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GECO.Corso.Web.Services;

/// <param name="Previsto">Il tipo di accesso dà diritto all'attestato (piano Base, Avanzato o Pro).</param>
/// <param name="Mancanti">Lezioni del piano ancora da completare.</param>
public record SituazioneAttestato(bool Previsto, string Nome, Piano Piano, int Totale, List<(string Numero, string Titolo)> Mancanti, List<Attestato> Emessi)
{
    public Attestato? DelPiano => Emessi.FirstOrDefault(a => a.Piano == Piano);
    public bool PuoEmettere => Previsto && DelPiano is null && Totale > 0 && Mancanti.Count == 0;
}

/// <summary>
/// Attestato di completamento: spetta a chi ha completato tutte le lezioni pronte del proprio piano.
/// Si conta sul piano e non su ciò che è aperto oggi: chi paga a rate lo ottiene solo a corso tutto sbloccato.
/// </summary>
public class AttestatoService(CorsoDbContext db, TimeProvider time)
{
    public async Task<SituazioneAttestato?> SituazioneAsync(Guid studenteId, CancellationToken ct = default)
    {
        var s = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == studenteId, ct);
        if (s is null) return null;
        var emessi = await db.Attestati.AsNoTracking().Where(a => a.StudenteId == studenteId).OrderByDescending(a => a.EmessoIl).ToListAsync(ct);
        var previsto = s.Stato == StatoStudente.Attivo && !s.SoloModuli && s.Piano >= Piano.Base;
        var richieste = previsto ? await RichiesteAsync(s.Piano, ct) : [];
        var fatte = (await db.Avanzamenti.AsNoTracking().Where(a => a.StudenteId == studenteId && a.CompletataIl != null).Select(a => a.LezioneId).ToListAsync(ct)).ToHashSet();
        return new SituazioneAttestato(previsto, s.Nome, s.Piano, richieste.Count,
            richieste.Where(r => !fatte.Contains(r.Lezione.Id)).Select(r => (r.Lezione.Numero, r.Lezione.Titolo)).ToList(), emessi);
    }

    /// <summary>Le lezioni pubblicate e pronte del piano: quelle «in arrivo» (senza video né allegati) non si possono completare.</summary>
    private async Task<List<(Lezione Lezione, string Modulo)>> RichiesteAsync(Piano piano, CancellationToken ct)
    {
        var moduli = await db.Moduli.AsNoTracking().Include(m => m.Lezioni).ThenInclude(l => l.Allegati).OrderBy(m => m.Ordine).ToListAsync(ct);
        return moduli.SelectMany(m => m.Lezioni.OrderBy(l => l.Ordine)
            .Where(l => l.Pubblicata && l.PianoMinimo <= piano && (l.HaVideo || l.Allegati.Count > 0))
            .Select(l => (l, m.Titolo))).ToList();
    }

    /// <summary>Emette l'attestato del piano attuale (o restituisce quello già emesso). Il nome è quello confermato dallo studente.</summary>
    public async Task<(Attestato? Attestato, string? Errore)> EmettiAsync(Guid studenteId, string? nome, CancellationToken ct = default)
    {
        var s = await SituazioneAsync(studenteId, ct);
        if (s is null) return (null, "Studente non trovato.");
        if (s.DelPiano is { } gia) return (gia, null);
        if (!s.PuoEmettere) return (null, "L'attestato si ottiene completando tutte le lezioni del tuo piano.");
        var pulito = string.Join(' ', (nome ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (pulito.Length < 3 || pulito.Length > 80) return (null, "Scrivi il tuo nome e cognome come devono comparire sull'attestato.");

        var competenze = (await RichiesteAsync(s.Piano, ct))
            .GroupBy(r => r.Modulo)
            .Select(g => new CompetenzeModulo(g.Key, g.SelectMany(r => (r.Lezione.Competenze ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).Distinct().ToList()))
            .Where(c => c.Voci.Count > 0).ToList();
        var a = new Attestato
        {
            StudenteId = studenteId, Nome = pulito, Piano = s.Piano, EmessoIl = time.GetUtcNow().UtcDateTime,
            Codice = NuovoCodice(), Competenze = competenze,
        };
        db.Attestati.Add(a);
        db.Eventi.Add(Evento.Create(TipoEvento.AttestatoEmesso, a.EmessoIl, studenteId, dettaglio: $"{a.Piano} {a.Codice}"));
        await db.SaveChangesAsync(ct);
        return (a, null);
    }

    public Task<Attestato?> PerCodiceAsync(string codice, CancellationToken ct = default)
        => db.Attestati.AsNoTracking().FirstOrDefaultAsync(a => a.Codice == codice.Trim().ToUpper(), ct);

    private static string NuovoCodice()
    {
        const string alfabeto = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";   // senza lettere e cifre che si confondono
        var c = RandomNumberGenerator.GetString(alfabeto, 12);
        return $"{c[..4]}-{c[4..8]}-{c[8..]}";
    }
}
