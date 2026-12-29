using GECO.Corso.Domain.Entities;
using GECO.Corso.Domain.Enums;
using GECO.Corso.Infrastructure.Seeding;
using GECO.Corso.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GECO.Corso.IntegrationTests.Persistence;

/// <summary>`--allinea-catalogo`: porta un database "di prima" alla struttura del corso del 23/11/2026, senza fare danni e ripetibile.</summary>
public class AllineamentoTests
{
    private static AllineamentoCatalogo Allinea(CorsoWebApplicationFactory f) => f.Services.GetRequiredService<AllineamentoCatalogo>();

    /// <summary>Riporta il database a com'era in produzione prima dell'allineamento: niente modulo V, con 4.5 e 5.3, 3.2 «Telegram», 4.3 pubblicata.</summary>
    private static async Task<CorsoWebApplicationFactory> VecchioAsync()
    {
        var f = new CorsoWebApplicationFactory();
        _ = f.NewClient();
        await f.WithDbAsync(async (db, _) =>
        {
            var v = db.Moduli.Single(m => m.Codice == "V");
            db.Lezioni.RemoveRange(db.Lezioni.Where(l => l.ModuloId == v.Id));
            db.Moduli.Remove(v);
            db.Moduli.Single(m => m.Codice == "6").Ordine = 9;
            db.Lezioni.Add(Lezione.Create(db.Moduli.Single(m => m.Codice == "4"), "4.5", "Portfolio, CV e colloquio", Piano.Base, 200));
            db.Lezioni.Add(Lezione.Create(db.Moduli.Single(m => m.Codice == "5"), "5.3", "Preventivo dettagliato e contratto", Piano.Avanzato, 201));
            db.Lezioni.Single(l => l.Numero == "3.2").Titolo = "Telegram";
            db.Lezioni.Single(l => l.Numero == "4.3").Pubblicata = true;
            db.Lezioni.Single(l => l.Numero == "2.3").Pubblicata = true;
            await db.SaveChangesAsync();
            return 0;
        });
        return f;
    }

    [Fact]
    public async Task L_anteprima_dice_cosa_farebbe_e_non_cambia_nulla()
    {
        using var f = await VecchioAsync();
        var passi = await Allinea(f).EseguiAsync(soloAnteprima: true);

        Assert.Equal(["Crea", "Rinomina", "Nascondi", "Elimina", "Elimina"], passi.Select(p => p.Azione));
        Assert.All(passi, p => Assert.False(p.Applicato));
        Assert.False(await f.WithDbAsync((db, _) => db.Moduli.AnyAsync(m => m.Codice == "V")));
        Assert.True(await f.WithDbAsync((db, _) => db.Lezioni.AnyAsync(l => l.Numero == "4.5")));
        Assert.Equal("Telegram", await f.WithDbAsync((db, _) => db.Lezioni.Where(l => l.Numero == "3.2").Select(l => l.Titolo).SingleAsync()));
        Assert.True(await f.WithDbAsync((db, _) => db.Lezioni.Where(l => l.Numero == "4.3").Select(l => l.Pubblicata).SingleAsync()));
    }

    [Fact]
    public async Task Applicato_porta_il_catalogo_alla_nuova_struttura()
    {
        using var f = await VecchioAsync();
        Directory.CreateDirectory(Path.Combine(f.VideoRoot, "_poster"));
        await File.WriteAllBytesAsync(Path.Combine(f.VideoRoot, "_poster", "4.5.jpg"), [0xFF, 0xD8, 0xFF, 1]);

        var passi = await Allinea(f).EseguiAsync(soloAnteprima: false);

        Assert.All(passi, p => Assert.True(p.Applicato, p.Dettaglio));
        var moduli = await f.WithDbAsync((db, _) => db.Moduli.AsNoTracking().OrderBy(m => m.Ordine).Select(m => m.Codice).ToListAsync());
        Assert.Equal(["0", "W", "1", "2", "3", "4", "P", "5", "V", "6"], moduli);
        var v = await f.WithDbAsync((db, _) => db.Lezioni.AsNoTracking().Where(l => l.Modulo!.Codice == "V").OrderBy(l => l.Ordine).ToListAsync());
        Assert.Equal(["V.1", "V.2", "V.3", "V.4"], v.Select(l => l.Numero));
        Assert.All(v, l => { Assert.Equal(Piano.Avanzato, l.PianoMinimo); Assert.False(l.Pubblicata); });
        Assert.Equal("Il chatbot chiede a Giulia su Telegram", await f.WithDbAsync((db, _) => db.Lezioni.Where(l => l.Numero == "3.2").Select(l => l.Titolo).SingleAsync()));
        Assert.False(await f.WithDbAsync((db, _) => db.Lezioni.Where(l => l.Numero == "4.3").Select(l => l.Pubblicata).SingleAsync()));
        Assert.False(await f.WithDbAsync((db, _) => db.Lezioni.AnyAsync(l => l.Numero == "4.5" || l.Numero == "5.3")));
        Assert.False(File.Exists(Path.Combine(f.VideoRoot, "_poster", "4.5.jpg")));                      // la copertina se ne va con la lezione
        Assert.True(await f.WithDbAsync((db, _) => db.Lezioni.Where(l => l.Numero == "2.3").Select(l => l.Pubblicata).SingleAsync()));   // il resto non si tocca
        Assert.Equal(Enumerable.Range(1, 10), await f.WithDbAsync((db, _) => db.Moduli.AsNoTracking().OrderBy(m => m.Ordine).Select(m => m.Ordine).ToListAsync()));
    }

    [Fact]
    public async Task Una_seconda_esecuzione_non_cambia_nulla()
    {
        using var f = await VecchioAsync();
        await Allinea(f).EseguiAsync(false);
        var righe = await f.WithDbAsync((db, _) => db.Lezioni.CountAsync());

        Assert.Empty(await Allinea(f).EseguiAsync(false));
        Assert.Empty(await Allinea(f).EseguiAsync(true));
        Assert.Equal(righe, await f.WithDbAsync((db, _) => db.Lezioni.CountAsync()));
    }

    [Fact]
    public async Task Una_lezione_tolta_ma_usata_non_viene_eliminata()
    {
        using var f = await VecchioAsync();
        var studente = await f.CreaStudenteAsync("s@test.it", Piano.Pro);
        await f.WithDbAsync(async (db, _) =>
        {
            var l = db.Lezioni.Single(x => x.Numero == "5.3");
            db.Avanzamenti.Add(Avanzamento.Create(studente.Id, l.Id, DateTime.UtcNow));
            var con = db.Lezioni.Single(x => x.Numero == "4.5");
            con.CartellaHls = "4.5";                       // ha un video
            await db.SaveChangesAsync();
            return 0;
        });

        var passi = await Allinea(f).EseguiAsync(false);

        Assert.Equal(2, passi.Count(p => p.Azione == "Salta"));
        Assert.Contains(passi, p => p.Dettaglio.Contains("5.3") && p.Dettaglio.Contains("avanzamento"));
        Assert.Contains(passi, p => p.Dettaglio.Contains("4.5") && p.Dettaglio.Contains("video"));
        Assert.True(await f.WithDbAsync((db, _) => db.Lezioni.AnyAsync(l => l.Numero == "5.3")));
        Assert.True(await f.WithDbAsync((db, _) => db.Lezioni.AnyAsync(l => l.Numero == "4.5")));
        Assert.Equal(1, await f.WithDbAsync((db, _) => db.Avanzamenti.CountAsync()));
    }

    [Fact]
    public async Task Un_titolo_corretto_dall_admin_non_viene_sovrascritto()
    {
        using var f = await VecchioAsync();
        await f.WithDbAsync(async (db, _) => { db.Lezioni.Single(l => l.Numero == "3.2").Titolo = "Il bot su Telegram (titolo dell'admin)"; await db.SaveChangesAsync(); return 0; });

        var passi = await Allinea(f).EseguiAsync(false);

        Assert.DoesNotContain(passi, p => p.Azione == "Rinomina");
        Assert.Equal("Il bot su Telegram (titolo dell'admin)", await f.WithDbAsync((db, _) => db.Lezioni.Where(l => l.Numero == "3.2").Select(l => l.Titolo).SingleAsync()));
    }
}
