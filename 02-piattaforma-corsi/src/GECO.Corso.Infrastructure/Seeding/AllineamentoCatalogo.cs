using GECO.Corso.Infrastructure.Content;
using GECO.Corso.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GECO.Corso.Infrastructure.Seeding;

public record PassoAllineamento(string Azione, string Dettaglio, bool Applicato);

/// <summary>
/// Porta un database esistente alla struttura del corso del 23/11/2026 (il seed da solo non basta: inserisce soltanto ciò che manca
/// e non tocca mai le righe esistenti). Si lancia a mano sul server con `--allinea-catalogo` e si può ripetere: una seconda volta non fa nulla.
/// <list type="bullet">
/// <item>crea il modulo «Vendita avanzata» (tra Consulenza e Tecnico avanzato) con V.1–V.4, bozze non pubblicate, piano Avanzato;</item>
/// <item>rinomina la 3.2 «Telegram» in «Il chatbot chiede a Giulia su Telegram» (solo se ha ancora il titolo vecchio);</item>
/// <item>nasconde la 4.3 (rimandata);</item>
/// <item>piano Starter (26/11/2026): crea il modulo «Webinar» (W.1, bozza) e porta a «Starter» il piano minimo delle lezioni dei moduli 1 e 2
/// (solo quelle che sono ancora «Base»: chi le ha già cambiate a mano non viene toccato);</item>
/// <item>elimina la 4.5 (tolta) e la 5.3 (confluita nella V.3) con file e copertine, ma solo se nessuno studente ha già avanzamenti o visioni su di esse e non hanno video né allegati.</item>
/// </list>
/// </summary>
public class AllineamentoCatalogo(IServiceScopeFactory scopes, ContenutiService contenuti)
{
    public const string TitoloVecchio32 = "Telegram";
    public static readonly string[] DaEliminare = ["4.5", "5.3"];
    private static readonly string[] DaNascondere = ["4.3"];

    public async Task<List<PassoAllineamento>> EseguiAsync(bool soloAnteprima, CancellationToken ct = default)
    {
        var passi = new List<PassoAllineamento>();
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CorsoDbContext>();
        var applica = !soloAnteprima;

        // 1. moduli e lezioni mancanti (il seed li crea al posto giusto)
        var moduliEsistenti = (await db.Moduli.Select(m => m.Codice).ToListAsync(ct)).ToHashSet();
        var lezioniEsistenti = (await db.Lezioni.Select(l => l.Numero).ToListAsync(ct)).ToHashSet();
        var moduliNuovi = CatalogoSeed.Moduli.Where(m => !moduliEsistenti.Contains(m.Codice)).Select(m => $"{m.Codice} {m.Titolo}").ToList();
        var lezioniNuove = CatalogoSeed.Lezioni.Where(l => !lezioniEsistenti.Contains(l.Numero)).Select(l => $"{l.Numero} {l.Titolo}").ToList();
        if (moduliNuovi.Count + lezioniNuove.Count > 0)
        {
            if (applica) await CatalogoSeed.SeedAsync(db, ct);
            passi.Add(new("Crea", $"moduli [{string.Join("; ", moduliNuovi)}] e lezioni (bozze non pubblicate) [{string.Join("; ", lezioniNuove)}]", applica));
        }

        // 2. titolo della 3.2
        var nuovo32 = CatalogoSeed.Lezioni.Single(l => l.Numero == "3.2").Titolo;
        var l32 = await db.Lezioni.FirstOrDefaultAsync(l => l.Numero == "3.2", ct);
        if (l32 is not null && l32.Titolo == TitoloVecchio32)
        {
            if (applica) { l32.Titolo = nuovo32; await db.SaveChangesAsync(ct); }
            passi.Add(new("Rinomina", $"3.2: «{TitoloVecchio32}» diventa «{nuovo32}»", applica));
        }

        // 3. lezioni rimandate: si nascondono, la riga resta (tornerà con altre lezioni di deploy)
        foreach (var numero in DaNascondere)
        {
            var l = await db.Lezioni.FirstOrDefaultAsync(x => x.Numero == numero, ct);
            if (l is null || !l.Pubblicata) continue;
            if (applica) { l.Pubblicata = false; await db.SaveChangesAsync(ct); }
            passi.Add(new("Nascondi", $"{numero} {l.Titolo}: rimandata, torna bozza non pubblicata", applica));
        }

        // 4. lezioni tolte: si eliminano solo se sono davvero vuote e nessuno le ha usate
        foreach (var numero in DaEliminare)
        {
            var l = await db.Lezioni.Include(x => x.Allegati).FirstOrDefaultAsync(x => x.Numero == numero, ct);
            if (l is null) continue;
            var avanzamenti = await db.Avanzamenti.CountAsync(a => a.LezioneId == l.Id, ct);
            var visioni = await db.SessioniVideo.CountAsync(s => s.LezioneId == l.Id, ct);
            var motivi = new List<string>();
            if (l.HaVideo) motivi.Add("ha un video");
            if (l.Allegati.Count > 0) motivi.Add($"ha {l.Allegati.Count} allegati");
            if (avanzamenti > 0) motivi.Add($"{avanzamenti} studenti hanno un avanzamento");
            if (visioni > 0) motivi.Add($"{visioni} visioni registrate");
            if (motivi.Count > 0) { passi.Add(new("Salta", $"{numero} {l.Titolo}: NON eliminata ({string.Join(", ", motivi)}). Eliminala dal pannello se sei sicuro.", false)); continue; }

            if (applica)
            {
                var esito = await contenuti.EliminaLezioneAsync(l.Id);
                passi.Add(new(esito.Ok ? "Elimina" : "Errore", $"{numero} {l.Titolo}{(esito.Ok ? ": eliminata con copertina e cartelle" : ": " + esito.Errore)}", esito.Ok));
            }
            else passi.Add(new("Elimina", $"{numero} {l.Titolo}: sarà eliminata (vuota, nessuno la usa)", false));
        }

        // 5. Starter: le lezioni dei moduli 1 e 2 si aprono anche a chi ha solo lo Starter (Base e superiori le vedono comunque)
        var daStarter = await db.Lezioni.Where(l => (l.Numero.StartsWith("1.") || l.Numero.StartsWith("2.")) && l.PianoMinimo == GECO.Corso.Domain.Enums.Piano.Base).ToListAsync(ct);
        if (daStarter.Count > 0)
        {
            if (applica) { foreach (var l in daStarter) l.PianoMinimo = GECO.Corso.Domain.Enums.Piano.Starter; await db.SaveChangesAsync(ct); }
            passi.Add(new("Starter", $"{daStarter.Count} lezioni dei moduli 1 e 2 passano al piano minimo Starter ({string.Join(", ", daStarter.Select(l => l.Numero).OrderBy(x => x))})", applica));
        }
        return passi;
    }
}
