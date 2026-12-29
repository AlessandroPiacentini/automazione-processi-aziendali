using GECO.Corso.Domain.Entities;
using GECO.Corso.Domain.Enums;
using GECO.Corso.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GECO.Corso.Infrastructure.Services;

public record GiornoPunto(string Giorno, int Studenti, double Ore);
/// <summary>Gravità: alta (da sistemare), media, info, bene.</summary>
public record Insight(string Gravita, string Titolo, string Testo, string? Numero = null);
public record QualitaVideo(int Sessioni, double PercStalli, double PercErrori, int? AltezzaMedia, double VelocitaMedia, double SecondiStalloMedi);
public record FunnelVendita(int VisiteVetrina, int ClicBase, int ClicAvanzato, int ClicPro, int PagamentiBase, int PagamentiAvanzato, int PagamentiPro, int UpsellVisti, int UpsellClic, int PassaggiPiano);

public record Panoramica(
    int Giorni, bool Interni, int StudentiAttivi, int StudentiTotali, int NuoviStudenti, double OreGuardate, int Sessioni,
    int LezioniCompletate, double CompletamentoMedio, List<GiornoPunto> PerGiorno, double[] MinutiPerOra,
    Dictionary<string, int> Dispositivi, QualitaVideo Qualita, FunnelVendita Vendita, List<Insight> Insight);

public record RigaLezioneAnalisi(
    Guid Id, string Numero, string Titolo, int? Durata, int Spettatori, int Sessioni, double Ore, double PercGuardata,
    double Completamento, int? AbbandonoSec, double Riviste, double PercStalli, int Segnalazioni);

public record Heatmap(int Durata, int NBin, int[] Spettatori, double[] Secondi, int[] SaltiDa, int[] SaltiA, int SpettatoriTotali);
public record SpettatoreLezione(Guid Id, string Nome, string Email, double PercGuardata, bool Completata, DateTime Ultimo, int Sessioni, double Ore);
public record DettaglioLezione(
    Guid Id, string Numero, string Titolo, int? Durata, Piano Piano, RigaLezioneAnalisi Riga, Heatmap Mappa, List<Insight> Insight,
    Dictionary<string, int> Dispositivi, Dictionary<int, int> Qualita, double VelocitaMedia, List<SpettatoreLezione> Spettatori);
public record RigaStudente(Guid Id, string Nome, string Email, Piano Piano, DateTime Creato, DateTime? UltimaAttivita, double Ore, int Completate, int Disponibili, int Sessioni30, string Stato);

/// <summary>Cosa fanno gli studenti e come guardano i video. Tutto in lettura, ogni chiamata apre il proprio scope (le pagine admin vivono in un circuito lungo).</summary>
public class AnalisiService(IServiceScopeFactory scopes, TimeProvider time)
{
    public const int MinSpettatori = 4;      // sotto questa soglia le indicazioni sui singoli video sarebbero rumore

    private static readonly TimeZoneInfo Fuso = Trova();
    private static TimeZoneInfo Trova()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("Europe/Rome"); }
        catch { return TimeZoneInfo.Utc; }
    }

    private async Task<T> InScopeAsync<T>(Func<CorsoDbContext, DateTime, Task<T>> f)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await f(scope.ServiceProvider.GetRequiredService<CorsoDbContext>(), time.GetUtcNow().UtcDateTime);
    }

    public static string Tempo(double secondi)
    {
        var s = (int)Math.Max(0, Math.Round(secondi));
        return s >= 3600 ? $"{s / 3600}:{s % 3600 / 60:00}:{s % 60:00}" : $"{s / 60}:{s % 60:00}";
    }

    private static async Task<HashSet<Guid>> InterniAsync(CorsoDbContext db, bool includi)
        => includi ? [] : (await db.Users.AsNoTracking().Where(u => u.Interno).Select(u => u.Id).ToListAsync()).ToHashSet();

    // ================================================================ panoramica

    public Task<Panoramica> PanoramicaAsync(int giorni, bool includiInterni) => InScopeAsync(async (db, adesso) =>
    {
        giorni = Math.Clamp(giorni, 1, 365);
        var da = adesso.Date.AddDays(-(giorni - 1));
        var interni = await InterniAsync(db, includiInterni);

        var sessioni = (await db.SessioniVideo.AsNoTracking().Where(s => s.Inizio >= da).ToListAsync()).Where(s => !interni.Contains(s.StudenteId)).ToList();
        var tipi = new[] { TipoEvento.Login, TipoEvento.PaginaVista, TipoEvento.VideoAperto, TipoEvento.LezioneCompletata, TipoEvento.UpsellVisto, TipoEvento.UpsellClic, TipoEvento.PianoCambiato };
        var eventi = (await db.Eventi.AsNoTracking().Where(e => e.Quando >= da && tipi.Contains(e.Tipo) && e.StudenteId != null)
            .Select(e => new { e.Tipo, Id = e.StudenteId!.Value, e.Quando }).ToListAsync()).Where(e => !interni.Contains(e.Id)).ToList();
        var utenti = (await db.Users.AsNoTracking().Select(u => new { u.Id, u.Piano, u.Stato, u.CreatoIl, u.Interno }).ToListAsync()).Where(u => includiInterni || !u.Interno).ToList();
        var lezioni = await db.Lezioni.AsNoTracking().Select(l => new { l.Id, l.PianoMinimo, l.Pubblicata }).ToListAsync();
        var completate = (await db.Avanzamenti.AsNoTracking().Where(a => a.CompletataIl != null).Select(a => new { a.StudenteId, a.LezioneId }).ToListAsync()).Where(a => !interni.Contains(a.StudenteId)).ToList();

        var attiviIds = sessioni.Select(s => s.StudenteId).Concat(eventi.Where(e => e.Tipo is TipoEvento.Login or TipoEvento.PaginaVista or TipoEvento.VideoAperto).Select(e => e.Id)).ToHashSet();

        // completamento medio del piano di ogni studente attivo (sulle lezioni pubblicate che il suo piano comprende)
        var comp = new List<double>();
        foreach (var u in utenti.Where(u => u.Stato == StatoStudente.Attivo))
        {
            var disp = lezioni.Where(l => l.Pubblicata && l.PianoMinimo <= u.Piano).Select(l => l.Id).ToHashSet();
            if (disp.Count == 0) continue;
            comp.Add(100.0 * completate.Count(c => c.StudenteId == u.Id && disp.Contains(c.LezioneId)) / disp.Count);
        }

        var perGiorno = new List<GiornoPunto>();
        for (var d = da; d <= adesso.Date; d = d.AddDays(1))
        {
            var ss = sessioni.Where(s => s.Inizio.Date == d).ToList();
            var ids = ss.Select(s => s.StudenteId).Concat(eventi.Where(e => e.Quando.Date == d && e.Tipo is TipoEvento.Login or TipoEvento.PaginaVista or TipoEvento.VideoAperto).Select(e => e.Id)).ToHashSet();
            perGiorno.Add(new GiornoPunto(d.ToString("yyyy-MM-dd"), ids.Count, Math.Round(ss.Sum(s => s.SecondiGuardati) / 3600, 2)));
        }

        var perOra = new double[24];
        foreach (var s in sessioni) perOra[TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(s.Inizio, DateTimeKind.Utc), Fuso).Hour] += s.SecondiGuardati / 60;

        var disps = sessioni.GroupBy(s => s.Dispositivo).ToDictionary(g => g.Key, g => g.Count());
        var conAlt = sessioni.Where(s => s.Altezza is > 0).ToList();
        var secTot = sessioni.Sum(s => s.SecondiGuardati);
        var qualita = new QualitaVideo(sessioni.Count,
            sessioni.Count == 0 ? 0 : 100.0 * sessioni.Count(s => s.Stalli > 0) / sessioni.Count,
            sessioni.Count == 0 ? 0 : 100.0 * sessioni.Count(s => s.Errori > 0) / sessioni.Count,
            conAlt.Count == 0 ? null : (int)Math.Round(conAlt.Average(s => s.Altezza!.Value)),
            secTot > 0 ? Math.Round(sessioni.Sum(s => s.SecondiPerVelocita) / secTot, 2) : 1,
            sessioni.Count(s => s.Stalli > 0) is var ns and > 0 ? Math.Round(sessioni.Sum(s => s.SecondiStallo) / ns, 1) : 0);

        var giornoDa = da.ToString("yyyy-MM-dd");
        var contatori = (await db.Contatori.AsNoTracking().Where(c => string.Compare(c.Giorno, giornoDa) >= 0).ToListAsync()).GroupBy(c => c.Chiave).ToDictionary(g => g.Key, g => g.Sum(c => c.Valore));
        int C(string k) => contatori.GetValueOrDefault(k);
        var pagati = await db.Pagamenti.AsNoTracking().Where(p => p.Stato == StatoPagamento.Pagato && p.PagatoIl >= da).Select(p => p.Piano).ToListAsync();
        var vendita = new FunnelVendita(C("vetrina:visita"), C("vetrina:clic:base"), C("vetrina:clic:avanzato"), C("vetrina:clic:pro"),
            pagati.Count(p => p == Piano.Base), pagati.Count(p => p == Piano.Avanzato), pagati.Count(p => p == Piano.Pro),
            eventi.Count(e => e.Tipo == TipoEvento.UpsellVisto), eventi.Count(e => e.Tipo == TipoEvento.UpsellClic), eventi.Count(e => e.Tipo == TipoEvento.PianoCambiato));

        var p = new Panoramica(giorni, includiInterni, attiviIds.Count, utenti.Count(u => u.Stato == StatoStudente.Attivo), utenti.Count(u => u.CreatoIl >= da),
            Math.Round(secTot / 3600, 1), sessioni.Count, eventi.Count(e => e.Tipo == TipoEvento.LezioneCompletata), comp.Count == 0 ? 0 : Math.Round(comp.Average(), 0),
            perGiorno, perOra, disps, qualita, vendita, []);
        return p with { Insight = await InsightGeneraliAsync(db, p, includiInterni, interni) };
    });

    private async Task<List<Insight>> InsightGeneraliAsync(CorsoDbContext db, Panoramica p, bool includi, HashSet<Guid> interni)
    {
        var r = new List<Insight>();
        if (p.Sessioni == 0 && p.StudentiAttivi == 0)
        {
            r.Add(new Insight("info", "Ancora nessun dato", "Le statistiche compaiono appena gli studenti guardano le prime lezioni. Per provarle subito entra con un account di prova e guarda un video."));
            return r;
        }
        var righe = await LezioniAsync(includi);
        foreach (var l in righe.Where(l => l.Spettatori >= MinSpettatori && l.Completamento < 50).OrderBy(l => l.Completamento).Take(3))
            r.Add(new Insight("alta", $"Lezione {l.Numero}: la completa solo il {l.Completamento:0}%", $"«{l.Titolo}» ha {l.Spettatori} spettatori ma pochi arrivano in fondo. Apri il dettaglio per vedere dove se ne vanno.", l.Numero));
        foreach (var l in righe.Where(l => l.Spettatori >= MinSpettatori && l.AbbandonoSec is not null).OrderByDescending(l => l.Segnalazioni).Take(2))
            r.Add(new Insight("media", $"Lezione {l.Numero}: un punto dove si perde pubblico", $"Il calo maggiore è intorno a {Tempo(l.AbbandonoSec!.Value)}.", l.Numero));

        if (p.Qualita.PercStalli >= 15 && p.Qualita.Sessioni >= 10)
            r.Add(new Insight("alta", "Il video si blocca spesso", $"Il {p.Qualita.PercStalli:0}% delle visioni ha avuto almeno un blocco (in media {p.Qualita.SecondiStalloMedi:0} secondi). Controlla la connessione del server e la qualità più bassa disponibile."));
        if (p.Qualita.PercErrori >= 3 && p.Qualita.Sessioni >= 10)
            r.Add(new Insight("alta", "Errori di riproduzione", $"Il {p.Qualita.PercErrori:0}% delle visioni ha avuto un errore. Guarda i log del server."));
        var totDisp = p.Dispositivi.Values.Sum();
        if (totDisp >= 10 && p.Dispositivi.GetValueOrDefault("mobile") * 2 >= totDisp)
            r.Add(new Insight("info", "Più della metà guarda da telefono", "Appunti, allegati e copertine devono funzionare bene su schermo piccolo. Prova le lezioni dal telefono."));
        if (p.Qualita.VelocitaMedia >= 1.4)
            r.Add(new Insight("info", "Si guarda più veloce del normale", $"Velocità media {p.Qualita.VelocitaMedia:0.0}x: forse il ritmo delle lezioni è lento, o il pubblico è già esperto."));

        var v = p.Vendita;
        if (v.VisiteVetrina >= 30 && (v.ClicBase + v.ClicAvanzato + v.ClicPro) * 100.0 / v.VisiteVetrina < 3)
            r.Add(new Insight("media", "Pochi clic sui piani", $"{v.VisiteVetrina} visite alla vetrina, solo {v.ClicBase + v.ClicAvanzato + v.ClicPro} clic su un piano. Rileggi il titolo e i prezzi."));
        if (v.UpsellVisti >= 20 && v.UpsellClic * 100.0 / v.UpsellVisti < 2)
            r.Add(new Insight("info", "L'invito a passare di piano non convince", $"Mostrato {v.UpsellVisti} volte, {v.UpsellClic} clic. Prova un testo più legato alla lezione che stanno guardando."));

        var fermi = (await StudentiAsync(includi)).Count(s => s.Stato == "A rischio");
        if (fermi > 0) r.Add(new Insight("media", $"{fermi} {(fermi == 1 ? "studente fermo" : "studenti fermi")} da una settimana", "Non entrano da 7 giorni o più e non hanno finito il piano. Un messaggio personale ora vale più di qualsiasi funzione."));
        var mai = (await StudentiAsync(includi)).Count(s => s.Stato == "Mai iniziato");
        if (mai > 0) r.Add(new Insight("alta", $"{mai} {(mai == 1 ? "studente non ha" : "studenti non hanno")} mai iniziato", "Hanno l'accesso da più di 3 giorni e non hanno guardato nulla: controlla che l'email di invito sia arrivata."));
        if (r.Count == 0) r.Add(new Insight("bene", "Nessun problema evidente", "I dati raccolti finora non mostrano punti critici."));
        return r;
    }

    // ================================================================ lezioni

    public Task<List<RigaLezioneAnalisi>> LezioniAsync(bool includiInterni) => InScopeAsync(async (db, adesso) =>
    {
        var interni = await InterniAsync(db, includiInterni);
        var lezioni = await db.Lezioni.AsNoTracking().Include(l => l.Modulo).OrderBy(l => l.Modulo!.Ordine).ThenBy(l => l.Ordine).ToListAsync();
        var sessioni = (await db.SessioniVideo.AsNoTracking().ToListAsync()).Where(s => !interni.Contains(s.StudenteId)).ToList();
        var bins = (await db.VisioniBin.AsNoTracking().Where(v => v.Secondi >= 2).Select(v => new { v.LezioneId, v.StudenteId, v.Bin, v.Secondi }).ToListAsync()).Where(v => !interni.Contains(v.StudenteId)).ToList();
        var salti = await db.SaltiBin.AsNoTracking().ToListAsync();
        var completate = (await db.Avanzamenti.AsNoTracking().Where(a => a.CompletataIl != null).Select(a => new { a.StudenteId, a.LezioneId }).ToListAsync()).Where(a => !interni.Contains(a.StudenteId)).ToList();

        var righe = new List<RigaLezioneAnalisi>();
        foreach (var l in lezioni)
        {
            var ss = sessioni.Where(s => s.LezioneId == l.Id).ToList();
            var studenti = ss.Select(s => s.StudenteId).Distinct().ToList();
            if (studenti.Count == 0) { righe.Add(new RigaLezioneAnalisi(l.Id, l.Numero, l.Titolo, l.DurataSecondi, 0, 0, 0, 0, 0, null, 0, 0, 0)); continue; }
            var bl = bins.Where(b => b.LezioneId == l.Id).ToList();
            var mappa = Mappa(l.DurataSecondi, studenti.Count, bl.Select(b => (b.Bin, b.Secondi)), salti.Where(x => x.LezioneId == l.Id));
            var nBin = Math.Max(1, mappa.NBin);
            var perStud = bl.GroupBy(b => b.StudenteId).Select(g => 100.0 * g.Count() / nBin).ToList();
            var ins = AnalizzaMappa(l.Numero, l.Titolo, mappa, out var abb, out var riviste);
            var comp = completate.Count(c => c.LezioneId == l.Id);
            righe.Add(new RigaLezioneAnalisi(l.Id, l.Numero, l.Titolo, l.DurataSecondi, studenti.Count, ss.Count, Math.Round(ss.Sum(s => s.SecondiGuardati) / 3600, 2),
                perStud.Count == 0 ? 0 : Math.Round(Math.Min(100, perStud.Average()), 0), Math.Round(100.0 * comp / studenti.Count, 0), abb, riviste,
                100.0 * ss.Count(s => s.Stalli > 0) / ss.Count, ins.Count(i => i.Gravita is "alta" or "media")));
        }
        return righe;
    });

    private static Heatmap Mappa(int? durata, int spettatoriTot, IEnumerable<(int Bin, float Secondi)> bins, IEnumerable<SaltoBin> salti)
    {
        var lista = bins.ToList();
        var maxBin = Math.Max(lista.Count == 0 ? 0 : lista.Max(b => b.Bin), salti.Any() ? salti.Max(s => s.Bin) : 0);
        var n = durata is > 0 ? (int)Math.Ceiling(durata.Value / (double)Analisi.SecondiPerBin) : maxBin + 1;
        n = Math.Max(n, maxBin + 1);
        var sp = new int[n]; var sec = new double[n]; var da = new int[n]; var a = new int[n];
        foreach (var (bin, s) in lista) { if (bin < n) { sp[bin]++; sec[bin] += s; } }
        foreach (var s in salti) { if (s.Bin < n) { if (s.Verso == VersoSalto.Partenza) da[s.Bin] += s.Conteggio; else a[s.Bin] += s.Conteggio; } }
        return new Heatmap(durata ?? n * Analisi.SecondiPerBin, n, sp, sec, da, a, spettatoriTot);
    }

    /// <summary>Trasforma la mappa di calore in indicazioni concrete. Con pochi spettatori non dice nulla: sarebbe rumore.</summary>
    public static List<Insight> AnalizzaMappa(string numero, string titolo, Heatmap m, out int? abbandonoSec, out double riviste)
    {
        abbandonoSec = null; riviste = 0;
        var r = new List<Insight>();
        var tot = m.SpettatoriTotali;
        var totSp = m.Spettatori.Sum();
        if (totSp > 0) riviste = Math.Round(m.Secondi.Sum() / (totSp * (double)Analisi.SecondiPerBin), 2);
        if (tot < MinSpettatori)
        {
            r.Add(new Insight("info", "Pochi dati", $"Servono almeno {MinSpettatori} spettatori per indicazioni affidabili (finora {tot}).", numero));
            return r;
        }
        var n = m.NBin;
        double Ret(int b) => b < 0 || b >= n ? 0 : Math.Min(1.0, m.Spettatori[b] / (double)tot);

        // calo maggiore in una finestra di 30 secondi (non nell'ultimo 15%: finire il video e andarsene è normale)
        const int fin = 6;
        double migliore = 0; var punto = -1;
        for (var b = 0; b + fin < n && b < n * 0.85; b++)
        {
            var calo = Ret(b) - Ret(b + fin);
            if (calo > migliore) { migliore = calo; punto = b; }
        }
        if (punto >= 0 && migliore >= 0.10)
        {
            abbandonoSec = punto * Analisi.SecondiPerBin;
            r.Add(new Insight(migliore >= 0.2 ? "alta" : "media", $"Calo di pubblico tra {Tempo(punto * 5)} e {Tempo((punto + fin) * 5)}",
                $"In questi 30 secondi perdi il {migliore * 100:0}% degli spettatori. Rivedi cosa succede lì: un passaggio lungo, un concetto difficile o un cambio di argomento.", numero));
        }
        var b20 = (int)(n * 0.2);
        if (Ret(b20) < 0.75)
            r.Add(new Insight("alta", "Molti se ne vanno all'inizio", $"Il {(1 - Ret(b20)) * 100:0}% non arriva al 20% del video ({Tempo(b20 * 5)}). L'apertura può essere più diretta: dì subito cosa si ottiene.", numero));

        // segmenti rivisti (probabile passaggio difficile o prezioso)
        var minSp = Math.Max(3, (int)Math.Ceiling(tot * 0.25));
        double Rewatch(int b) => m.Spettatori[b] >= minSp ? m.Secondi[b] / (m.Spettatori[b] * (double)Analisi.SecondiPerBin) : 0;
        var runs = new List<(int A, int B, double Max)>();
        for (var b = 0; b < n; b++)
        {
            if (Rewatch(b) < 1.4) continue;
            var a = b; var mx = 0.0;
            while (b < n && Rewatch(b) >= 1.4) { mx = Math.Max(mx, Rewatch(b)); b++; }
            if (b - a >= 2) runs.Add((a, b, mx));
        }
        foreach (var run in runs.OrderByDescending(x => x.Max).Take(2))
            r.Add(new Insight("info", $"Segmento rivisto: {Tempo(run.A * 5)}–{Tempo(run.B * 5)}", $"In media viene guardato {run.Max:0.0} volte. O è un passaggio difficile da capire, o contiene qualcosa che vale la pena riguardare: un buon posto per un esempio in più o per un appunto scritto.", numero));

        // salti: da dove si scappa, dove si cerca
        var soglia = Math.Max(3, (int)Math.Ceiling(tot * 0.10));
        var da = Enumerable.Range(0, n).Where(b => m.SaltiDa[b] >= soglia).OrderByDescending(b => m.SaltiDa[b]).FirstOrDefault(-1);
        if (da >= 0) r.Add(new Insight("media", $"Si salta via da {Tempo(da * 5)}", $"{m.SaltiDa[da]} persone saltano in avanti da qui: la parte è lenta o già nota.", numero));
        var a2 = Enumerable.Range(0, n).Where(b => m.SaltiA[b] >= soglia).OrderByDescending(b => m.SaltiA[b]).FirstOrDefault(-1);
        if (a2 >= 0) r.Add(new Insight("info", $"Si cerca {Tempo(a2 * 5)}", $"{m.SaltiA[a2]} persone saltano proprio qui: è la parte che cercano. Mettila prima o dagli un titolo.", numero));

        if (r.Count == 0) r.Add(new Insight("bene", "Nessun punto critico", "Il pubblico segue la lezione in modo regolare.", numero));
        return r;
    }

    public Task<DettaglioLezione?> DettaglioAsync(string numero, bool includiInterni) => InScopeAsync<DettaglioLezione?>(async (db, adesso) =>
    {
        var l = await db.Lezioni.AsNoTracking().FirstOrDefaultAsync(x => x.Numero == numero);
        if (l is null) return null;
        var interni = await InterniAsync(db, includiInterni);
        var ss = (await db.SessioniVideo.AsNoTracking().Where(s => s.LezioneId == l.Id).ToListAsync()).Where(s => !interni.Contains(s.StudenteId)).ToList();
        var studentiIds = ss.Select(s => s.StudenteId).Distinct().ToList();
        var bl = (await db.VisioniBin.AsNoTracking().Where(v => v.LezioneId == l.Id && v.Secondi >= 2).ToListAsync()).Where(v => !interni.Contains(v.StudenteId)).ToList();
        var salti = await db.SaltiBin.AsNoTracking().Where(s => s.LezioneId == l.Id).ToListAsync();
        var mappa = Mappa(l.DurataSecondi, studentiIds.Count, bl.Select(b => (b.Bin, b.Secondi)), salti);
        var ins = AnalizzaMappa(l.Numero, l.Titolo, mappa, out var abb, out var riviste);

        var completate = (await db.Avanzamenti.AsNoTracking().Where(a => a.LezioneId == l.Id && a.CompletataIl != null).Select(a => a.StudenteId).ToListAsync()).Where(id => !interni.Contains(id)).ToHashSet();
        var perc = bl.GroupBy(b => b.StudenteId).ToDictionary(g => g.Key, g => Math.Min(100, 100.0 * g.Count() / Math.Max(1, mappa.NBin)));
        var utenti = await db.Users.AsNoTracking().Where(u => studentiIds.Contains(u.Id)).Select(u => new { u.Id, u.Nome, u.Email }).ToDictionaryAsync(u => u.Id);
        var spettatori = studentiIds.Select(id =>
        {
            var mine = ss.Where(s => s.StudenteId == id).ToList();
            return new SpettatoreLezione(id, utenti.GetValueOrDefault(id)?.Nome ?? "?", utenti.GetValueOrDefault(id)?.Email ?? "", Math.Round(perc.GetValueOrDefault(id), 0), completate.Contains(id), mine.Max(s => s.Ultimo), mine.Count, Math.Round(mine.Sum(s => s.SecondiGuardati) / 3600, 2));
        }).OrderByDescending(s => s.Ultimo).ToList();

        var compl = studentiIds.Count == 0 ? 0 : Math.Round(100.0 * completate.Count / studentiIds.Count, 0);
        var stalli = ss.Count == 0 ? 0 : 100.0 * ss.Count(s => s.Stalli > 0) / ss.Count;
        var secTot = ss.Sum(s => s.SecondiGuardati);
        var vel = secTot > 0 ? Math.Round(ss.Sum(s => s.SecondiPerVelocita) / secTot, 2) : 1;
        if (studentiIds.Count >= MinSpettatori)
        {
            if (compl < 50) ins.Insert(0, new Insight("alta", $"La completa solo il {compl:0}%", "Meno della metà di chi inizia arriva in fondo.", l.Numero));
            else if (compl >= 80) ins.Add(new Insight("bene", $"La completa l'{compl:0}%", "Ottimo risultato per questa lezione.", l.Numero));
            if (stalli >= 15 && ss.Count >= 5) ins.Add(new Insight("alta", "Il video si blocca", $"Il {stalli:0}% delle visioni ha avuto un blocco: controlla questo file video.", l.Numero));
            if (vel >= 1.4) ins.Add(new Insight("info", "Si guarda veloce", $"Velocità media {vel:0.0}x: il ritmo potrebbe essere lento.", l.Numero));
        }

        var riga = new RigaLezioneAnalisi(l.Id, l.Numero, l.Titolo, l.DurataSecondi, studentiIds.Count, ss.Count, Math.Round(secTot / 3600, 2),
            perc.Count == 0 ? 0 : Math.Round(perc.Values.Average(), 0), compl, abb, riviste, stalli, ins.Count(i => i.Gravita is "alta" or "media"));
        var qual = ss.Where(s => s.Altezza is > 0).GroupBy(s => s.Altezza!.Value).OrderBy(g => g.Key).ToDictionary(g => g.Key, g => g.Count());
        return new DettaglioLezione(l.Id, l.Numero, l.Titolo, l.DurataSecondi, l.PianoMinimo, riga, mappa, ins,
            ss.GroupBy(s => s.Dispositivo).ToDictionary(g => g.Key, g => g.Count()), qual, vel, spettatori);
    });

    // ================================================================ studenti

    public Task<List<RigaStudente>> StudentiAsync(bool includiInterni) => InScopeAsync(async (db, adesso) =>
    {
        var utenti = (await db.Users.AsNoTracking().Where(u => u.Stato == StatoStudente.Attivo).ToListAsync()).Where(u => includiInterni || !u.Interno).ToList();
        var lezioni = await db.Lezioni.AsNoTracking().Where(l => l.Pubblicata).Select(l => new { l.Id, l.PianoMinimo }).ToListAsync();
        var sessioni = await db.SessioniVideo.AsNoTracking().Select(s => new { s.StudenteId, s.Inizio, s.Ultimo, s.SecondiGuardati }).ToListAsync();
        var completate = await db.Avanzamenti.AsNoTracking().Where(a => a.CompletataIl != null).Select(a => new { a.StudenteId, a.LezioneId }).ToListAsync();
        var ultimiEv = await db.Eventi.AsNoTracking().Where(e => e.StudenteId != null && (e.Tipo == TipoEvento.PaginaVista || e.Tipo == TipoEvento.Login || e.Tipo == TipoEvento.VideoAperto))
            .GroupBy(e => e.StudenteId!.Value).Select(g => new { Id = g.Key, Ultimo = g.Max(e => e.Quando) }).ToListAsync();
        var ultimoEv = ultimiEv.ToDictionary(x => x.Id, x => x.Ultimo);

        var righe = new List<RigaStudente>();
        foreach (var u in utenti)
        {
            var mie = sessioni.Where(s => s.StudenteId == u.Id).ToList();
            var disp = lezioni.Where(l => l.PianoMinimo <= u.Piano).Select(l => l.Id).ToHashSet();
            var fatte = completate.Count(c => c.StudenteId == u.Id && disp.Contains(c.LezioneId));
            var ultimo = new[] { u.UltimoAccesso, mie.Count == 0 ? null : (DateTime?)mie.Max(s => s.Ultimo), ultimoEv.TryGetValue(u.Id, out var e) ? e : (DateTime?)null }.Where(d => d != null).DefaultIfEmpty(null).Max();
            string stato;
            if (disp.Count == 0) stato = "Nessuna lezione";
            else if (ultimo is null && adesso - u.CreatoIl > TimeSpan.FromDays(3) && mie.Count == 0) stato = "Mai iniziato";
            else if (fatte >= disp.Count) stato = "Ha finito";
            else if (ultimo is not null && adesso - ultimo.Value >= TimeSpan.FromDays(7)) stato = "A rischio";
            else stato = "Attivo";
            righe.Add(new RigaStudente(u.Id, u.Nome, u.Email ?? "", u.Piano, u.CreatoIl, ultimo, Math.Round(mie.Sum(s => s.SecondiGuardati) / 3600, 1), fatte, disp.Count,
                mie.Count(s => s.Inizio >= adesso.AddDays(-30)), stato));
        }
        return righe.OrderBy(r => r.Stato switch { "A rischio" => 0, "Mai iniziato" => 1, "Attivo" => 2, "Ha finito" => 3, _ => 4 }).ThenByDescending(r => r.UltimaAttivita).ToList();
    });

    /// <summary>Esportazione per lezione (CSV): una riga per pezzetto di 5 secondi.</summary>
    public async Task<string> CsvLezioneAsync(string numero, bool includiInterni)
    {
        var d = await DettaglioAsync(numero, includiInterni);
        if (d is null) return "";
        var sb = new System.Text.StringBuilder("secondo;spettatori;secondi_guardati;salti_da;salti_a\n");
        for (var b = 0; b < d.Mappa.NBin; b++) sb.Append($"{b * Analisi.SecondiPerBin};{d.Mappa.Spettatori[b]};{d.Mappa.Secondi[b]:0.0};{d.Mappa.SaltiDa[b]};{d.Mappa.SaltiA[b]}\n");
        return sb.ToString();
    }
}
