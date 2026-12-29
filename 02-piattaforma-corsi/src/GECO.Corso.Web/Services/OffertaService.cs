using GECO.Corso.Domain.Enums;
using GECO.Corso.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GECO.Corso.Web.Services;

/// <summary>Una riga della tabella di confronto: quante lezioni di un modulo sono incluse in ciascun piano.</summary>
public record RigaOfferta(string Codice, string Titolo, int Base, int Avanzato, int Pro)
{
    public int Per(Piano p) => p switch { Piano.Base => Base, Piano.Avanzato => Avanzato, _ => Pro };
}

/// <summary>Cosa comprende ogni piano, contato dal catalogo reale (non scritto a mano: se cambi una lezione di piano, la vetrina si aggiorna). Contano solo le lezioni pubblicate: le bozze non entrano nei numeri.</summary>
public record Offerta(List<RigaOfferta> Moduli)
{
    public int Totale(Piano p) => Moduli.Sum(m => m.Per(p));
}

/// <summary>Una lezione che compare solo dal piano indicato in su (per «cosa sblocchi»).</summary>
public record LezionePiano(string Codice, string Modulo, string Numero, string Titolo, Piano Piano);

public class OffertaService(CorsoDbContext db)
{
    /// <summary>Le lezioni pubblicate riservate ai piani superiori al Base, in ordine di corso. Le bozze non compaiono.</summary>
    public async Task<List<LezionePiano>> LezioniRiservateAsync(CancellationToken ct = default)
    {
        var moduli = await db.Moduli.AsNoTracking().Include(m => m.Lezioni).OrderBy(m => m.Ordine).ToListAsync(ct);
        return moduli.SelectMany(m => m.Lezioni.Where(l => l.Pubblicata && l.PianoMinimo > Piano.Base).OrderBy(l => l.Ordine)
            .Select(l => new LezionePiano(m.Codice, m.Titolo, l.Numero, l.Titolo, l.PianoMinimo))).ToList();
    }

    public async Task<Offerta> LeggiAsync(CancellationToken ct = default)
    {
        var moduli = await db.Moduli.AsNoTracking().Include(m => m.Lezioni).OrderBy(m => m.Ordine).ToListAsync(ct);
        var righe = moduli
            .Select(m => new RigaOfferta(m.Codice, m.Titolo,
                m.Lezioni.Count(l => l.Pubblicata && l.PianoMinimo <= Piano.Base),
                m.Lezioni.Count(l => l.Pubblicata && l.PianoMinimo <= Piano.Avanzato),
                m.Lezioni.Count(l => l.Pubblicata)))
            .Where(r => r.Pro > 0)
            .ToList();
        return new Offerta(righe);
    }
}

/// <summary>Cosa si sblocca passando al piano successivo, dal punto di vista di uno studente.</summary>
public record Sblocco(Piano Prossimo, int Lezioni, int Moduli, List<string> Esempi);
