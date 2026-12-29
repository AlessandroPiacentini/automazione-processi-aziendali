using System.Collections.Concurrent;
using GECO.Corso.Domain.Entities;
using GECO.Corso.Domain.Enums;
using GECO.Corso.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace GECO.Corso.Infrastructure.Services;

/// <summary>
/// Quello che il lettore video manda ogni ~15 secondi: solo le novità dall'invio precedente.
/// Gli intervalli sono [da, a] in secondi del video realmente riprodotti; i salti sono [da, a] in secondi.
/// </summary>
public record TelemetriaInput(
    Guid Sessione, Guid LezioneId, int Seq,
    double[][]? Intervalli, double[][]? Salti,
    int Pause, int Stalli, double SecondiStallo, int Errori,
    double Velocita, int? Altezza, string? Dispositivo, double Posizione, bool Finita);

/// <summary>
/// Riceve la telemetria del lettore e la trasforma in statistiche: una riga per visione, una riga per ogni pezzetto di
/// 5 secondi guardato da ogni studente (la mappa di calore) e un contatore dei salti. Non si fida del client: ogni cifra è limitata.
/// </summary>
public class TelemetriaService(IServiceScopeFactory scopes, TimeProvider time)
{
    public const int MaxIntervalli = 100;
    public const int MaxSalti = 100;
    public const double MaxSecondiPerInvio = 900;        // un invio non può dichiarare più di 15 minuti di visione
    public const double MaxIntervallo = 600;
    private static readonly string[] Dispositivi = ["mobile", "tablet", "desktop"];

    /// <returns>False se la richiesta non è valida (lezione inesistente, sessione di un altro studente).</returns>
    public async Task<bool> RegistraAsync(Guid studenteId, TelemetriaInput x, CancellationToken ct = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CorsoDbContext>();
        var adesso = time.GetUtcNow().UtcDateTime;

        var durata = await db.Lezioni.AsNoTracking().Where(l => l.Id == x.LezioneId).Select(l => l.DurataSecondi).Cast<int?>().FirstOrDefaultAsync(ct);
        if (!await db.Lezioni.AnyAsync(l => l.Id == x.LezioneId, ct)) return false;
        var maxPos = durata is > 0 ? durata.Value + 2.0 : 4 * 3600.0;

        var s = await db.SessioniVideo.FirstOrDefaultAsync(v => v.Id == x.Sessione, ct);
        if (s is not null && (s.StudenteId != studenteId || s.LezioneId != x.LezioneId)) return false;
        if (s is null)
        {
            s = new SessioneVideo
            {
                Id = x.Sessione, StudenteId = studenteId, LezioneId = x.LezioneId, Inizio = adesso, Ultimo = adesso,
                Dispositivo = Dispositivi.Contains(x.Dispositivo ?? "") ? x.Dispositivo! : "desktop",
            };
            db.SessioniVideo.Add(s);
        }
        else if (x.Seq <= s.UltimoSeq) return true;     // consegna doppia dello stesso invio: già contata

        // ---- intervalli guardati
        var intervalli = new List<(double A, double B)>();
        double totale = 0;
        foreach (var iv in (x.Intervalli ?? []).Take(MaxIntervalli))
        {
            if (iv is not { Length: 2 } || double.IsNaN(iv[0]) || double.IsNaN(iv[1])) continue;
            var a = Math.Clamp(iv[0], 0, maxPos);
            var b = Math.Clamp(iv[1], 0, maxPos);
            if (b - a < 0.05) continue;
            b = Math.Min(b, a + MaxIntervallo);
            if (totale + (b - a) > MaxSecondiPerInvio) b = a + Math.Max(0, MaxSecondiPerInvio - totale);
            if (b - a < 0.05) break;
            totale += b - a;
            intervalli.Add((a, b));
        }

        var velocita = double.IsNaN(x.Velocita) ? 1 : Math.Clamp(x.Velocita, 0.25, 4);
        s.Ultimo = adesso;
        s.UltimoSeq = x.Seq;
        s.SecondiGuardati += totale;
        s.SecondiPerVelocita += totale * velocita;
        s.PosizioneMax = Math.Max(s.PosizioneMax, (int)Math.Min(Math.Max(x.Posizione, intervalli.Count > 0 ? intervalli.Max(i => i.B) : 0), maxPos));
        s.Pause += Math.Clamp(x.Pause, 0, 200);
        s.Stalli += Math.Clamp(x.Stalli, 0, 200);
        s.SecondiStallo += Math.Clamp(double.IsNaN(x.SecondiStallo) ? 0 : x.SecondiStallo, 0, 900);
        s.Errori += Math.Clamp(x.Errori, 0, 50);
        if (x.Altezza is > 0 and <= 4320) s.Altezza = x.Altezza;
        if (x.Finita) s.Finita = true;

        // ---- mappa di calore: secondi guardati in ogni pezzetto di 5 secondi
        var perBin = new Dictionary<int, double>();
        foreach (var (a, b) in intervalli)
            for (var bin = Analisi.Bin(a); bin <= Analisi.Bin(b - 0.001); bin++)
            {
                var da = Math.Max(a, bin * Analisi.SecondiPerBin);
                var aa = Math.Min(b, (bin + 1) * Analisi.SecondiPerBin);
                if (aa > da) perBin[bin] = perBin.GetValueOrDefault(bin) + (aa - da);
            }
        if (perBin.Count > 0)
        {
            var chiavi = perBin.Keys.ToList();
            var esistenti = await db.VisioniBin.Where(v => v.StudenteId == studenteId && v.LezioneId == x.LezioneId && chiavi.Contains(v.Bin)).ToDictionaryAsync(v => v.Bin, ct);
            foreach (var (bin, sec) in perBin)
            {
                if (esistenti.TryGetValue(bin, out var r)) r.Secondi += (float)sec;
                else db.VisioniBin.Add(new VisioneBin { StudenteId = studenteId, LezioneId = x.LezioneId, Bin = bin, Secondi = (float)sec });
            }
        }

        // ---- salti
        var salti = new Dictionary<(int Bin, VersoSalto V), int>();
        foreach (var sa in (x.Salti ?? []).Take(MaxSalti))
        {
            if (sa is not { Length: 2 } || double.IsNaN(sa[0]) || double.IsNaN(sa[1])) continue;
            var da = Math.Clamp(sa[0], 0, maxPos); var a = Math.Clamp(sa[1], 0, maxPos);
            if (Math.Abs(a - da) < 2) continue;
            s.Salti++;
            salti[(Analisi.Bin(da), VersoSalto.Partenza)] = salti.GetValueOrDefault((Analisi.Bin(da), VersoSalto.Partenza)) + 1;
            salti[(Analisi.Bin(a), VersoSalto.Arrivo)] = salti.GetValueOrDefault((Analisi.Bin(a), VersoSalto.Arrivo)) + 1;
        }
        if (salti.Count > 0)
        {
            var bins = salti.Keys.Select(k => k.Bin).Distinct().ToList();
            var es = await db.SaltiBin.Where(v => v.LezioneId == x.LezioneId && bins.Contains(v.Bin)).ToListAsync(ct);
            foreach (var ((bin, v), n) in salti)
            {
                var r = es.FirstOrDefault(e => e.Bin == bin && e.Verso == v);
                if (r is null) db.SaltiBin.Add(new SaltoBin { LezioneId = x.LezioneId, Bin = bin, Verso = v, Conteggio = n });
                else r.Conteggio += n;
            }
        }

        await db.SaveChangesAsync(ct);
        return true;
    }
}

/// <summary>Registra eventi di navigazione e di vendita, senza rallentare la pagina e senza duplicati ravvicinati.</summary>
public class AnalisiRegistro(IServiceScopeFactory scopes, TimeProvider time, Microsoft.Extensions.Logging.ILogger<AnalisiRegistro> log)
{
    private readonly ConcurrentDictionary<string, DateTime> _ultimo = new();

    private bool Nuovo(string chiave, TimeSpan finestra)
    {
        var adesso = time.GetUtcNow().UtcDateTime;
        if (_ultimo.Count > 5000) _ultimo.Clear();
        if (_ultimo.TryGetValue(chiave, out var t) && adesso - t < finestra) return false;
        _ultimo[chiave] = adesso;
        return true;
    }

    private async Task ScriviAsync(TipoEvento tipo, Guid studenteId, string dettaglio)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<CorsoDbContext>();
            db.Eventi.Add(Evento.Create(tipo, time.GetUtcNow().UtcDateTime, studenteId, null, dettaglio));
            await db.SaveChangesAsync();
        }
        catch (Exception ex) { log.LogWarning(ex, "Evento {Tipo} non registrato", tipo); /* le statistiche non devono mai rompere una pagina */ }
    }

    /// <summary>Pagina vista da uno studente (al massimo una volta ogni 30 secondi per la stessa pagina).</summary>
    public Task PaginaVistaAsync(Guid studenteId, string percorso)
        => Nuovo($"pv:{studenteId}:{percorso}", TimeSpan.FromSeconds(30)) ? ScriviAsync(TipoEvento.PaginaVista, studenteId, percorso) : Task.CompletedTask;

    /// <summary>L'invito a passare di piano è stato mostrato (al massimo una volta all'ora per punto della pagina).</summary>
    public Task UpsellVistoAsync(Guid studenteId, string origine)
        => Nuovo($"uv:{studenteId}:{origine}", TimeSpan.FromHours(1)) ? ScriviAsync(TipoEvento.UpsellVisto, studenteId, origine) : Task.CompletedTask;

    public Task UpsellClicAsync(Guid studenteId, string piano) => ScriviAsync(TipoEvento.UpsellClic, studenteId, piano);

    /// <summary>Conta un'azione anonima (visita alla vetrina, clic su un piano): solo il numero, per giorno.</summary>
    public async Task ContaAsync(string chiave)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<CorsoDbContext>();
            var giorno = time.GetUtcNow().UtcDateTime.ToString("yyyy-MM-dd");
            var n = await db.Contatori.Where(c => c.Giorno == giorno && c.Chiave == chiave).ExecuteUpdateAsync(s => s.SetProperty(c => c.Valore, c => c.Valore + 1));
            if (n == 0)
            {
                try { db.Contatori.Add(new ContatoreGiornaliero { Giorno = giorno, Chiave = chiave, Valore = 1 }); await db.SaveChangesAsync(); }
                catch (DbUpdateException)
                {
                    db.ChangeTracker.Clear();
                    await db.Contatori.Where(c => c.Giorno == giorno && c.Chiave == chiave).ExecuteUpdateAsync(s => s.SetProperty(c => c.Valore, c => c.Valore + 1));
                }
            }
        }
        catch (Exception ex) { log.LogWarning(ex, "Contatore {Chiave} non aggiornato", chiave); }
    }
}
