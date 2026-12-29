using GECO.Corso.Domain.Entities;
using GECO.Corso.Import;
using GECO.Corso.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GECO.Corso.Infrastructure.Content;

/// <summary>
/// Caricamento e conversione dei video dal pannello. Il file arriva intero sul server (cartella di lavoro), poi un solo
/// lavoratore alla volta lo converte in HLS con ffmpeg, estrae il poster e scambia la cartella del video a fine lavoro:
/// se qualcosa va storto il video precedente resta com'era.
/// </summary>
public class ConversioneService(
    IServiceScopeFactory scopes, IOptions<CorsoOptions> opts, PercorsiLezione percorsi, IMediaTools tools,
    TimeProvider time, ILogger<ConversioneService> log)
{
    public const long MaxVideoByte = 8L * 1024 * 1024 * 1024;

    /// <summary>Sveglia il lavoratore quando arriva un nuovo video.</summary>
    public static readonly SemaphoreSlim Segnale = new(0, int.MaxValue);

    private DateTime Adesso => time.GetUtcNow().UtcDateTime;

    // ------------------------------------------------------------ accodamento

    public async Task<Esito> SalvaVideoAsync(Guid lezioneId, string nomeFile, Stream contenuto, long? lunghezza, CancellationToken ct = default)
    {
        nomeFile = Path.GetFileName((nomeFile ?? "").Replace('\\', '/'));
        var ext = Path.GetExtension(nomeFile).ToLowerInvariant();
        if (!ContenutiService.EstensioniVideo.Contains(ext))
            return Esito.Male($"Tipo di file non ammesso ({ext}). Ammessi: {string.Join(", ", ContenutiService.EstensioniVideo)}.");
        if (lunghezza is > MaxVideoByte) return Esito.Male($"Il video supera il limite di {MaxVideoByte / 1024 / 1024 / 1024} GB.");

        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CorsoDbContext>();
            if (!await db.Lezioni.AnyAsync(l => l.Id == lezioneId, ct)) return Esito.Male("Lezione non trovata.");
            if (await db.Lavorazioni.AnyAsync(j => j.LezioneId == lezioneId && (j.Stato == StatoLavorazione.InCoda || j.Stato == StatoLavorazione.InCorso), ct))
                return Esito.Male("C'è già un video in coda o in conversione per questa lezione: aspetta che finisca.");
        }

        var dir = percorsi.LavoroDir(lezioneId);
        Directory.CreateDirectory(dir);
        if (lunghezza is { } len)
        {
            var libero = SpazioLibero(dir);
            // sorgente + conversione (circa 40% della sorgente a 3 qualità) + margine
            if (libero is { } l && l < (long)(len * 1.6) + 512L * 1024 * 1024)
                return Esito.Male($"Spazio insufficiente sul server ({libero / 1024 / 1024} MB liberi). Libera spazio e riprova.");
        }

        foreach (var vecchio in Directory.GetFiles(dir, "sorgente.*")) ContenutiService.TryDeleteFile(vecchio);
        var sorgente = Path.Combine(dir, "sorgente" + ext);
        long scritti;
        try
        {
            await using var fs = new FileStream(sorgente, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20, useAsync: true);
            scritti = await ContenutiService.CopiaConLimiteAsync(contenuto, fs, MaxVideoByte, ct);
        }
        catch (InvalidDataException)
        {
            ContenutiService.TryDeleteFile(sorgente);
            return Esito.Male("Il video supera il limite di dimensione.");
        }
        catch
        {
            ContenutiService.TryDeleteFile(sorgente); // upload interrotto: niente file a metà
            throw;
        }
        if (scritti == 0) { ContenutiService.TryDeleteFile(sorgente); return Esito.Male("Il file è vuoto."); }

        try { await tools.ProbeAsync(sorgente, ct); }
        catch (Exception ex) when (ex is InvalidOperationException or FileNotFoundException)
        {
            ContenutiService.TryDeleteFile(sorgente);
            return Esito.Male(ex is FileNotFoundException ? "Il server non ha ffmpeg: la conversione non è disponibile." : "Il file non è un video leggibile.");
        }

        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CorsoDbContext>();
            db.Lavorazioni.Add(Lavorazione.Create(lezioneId, nomeFile, scritti, Adesso));
            await db.SaveChangesAsync(ct);
        }
        Segnale.Release();
        return Esito.Bene();
    }

    private static long? SpazioLibero(string path)
    {
        try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))!).AvailableFreeSpace; }
        catch { return null; }
    }

    // ------------------------------------------------------------ lavorazione

    /// <summary>Dopo un riavvio, le conversioni rimaste a metà ripartono da capo.</summary>
    public async Task RiprendiInterrotteAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CorsoDbContext>();
        var rimaste = await db.Lavorazioni.Where(j => j.Stato == StatoLavorazione.InCorso).ToListAsync(ct);
        foreach (var j in rimaste) { j.Stato = StatoLavorazione.InCoda; j.Percentuale = 0; j.Messaggio = "Ripresa dopo un riavvio del server"; }
        if (rimaste.Count > 0) await db.SaveChangesAsync(ct);
    }

    /// <summary>Converte il video più vecchio in coda. False se non c'era nulla da fare.</summary>
    public async Task<bool> ProcessaProssimaAsync(CancellationToken ct)
    {
        Guid jobId, lezioneId;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CorsoDbContext>();
            var job = await db.Lavorazioni.Where(j => j.Stato == StatoLavorazione.InCoda).OrderBy(j => j.CreataIl).FirstOrDefaultAsync(ct);
            if (job is null) return false;
            job.Stato = StatoLavorazione.InCorso; job.IniziataIl = Adesso; job.Percentuale = 0; job.Messaggio = null;
            await db.SaveChangesAsync(ct);
            (jobId, lezioneId) = (job.Id, job.LezioneId);
        }

        var progresso = 0;
        using var fermaAggiornamenti = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var aggiorna = Task.Run(async () =>
        {
            var scritto = -1;
            while (!fermaAggiornamenti.IsCancellationRequested)
            {
                try { await Task.Delay(TimeSpan.FromSeconds(2), fermaAggiornamenti.Token); } catch (OperationCanceledException) { break; }
                var p = Volatile.Read(ref progresso);
                if (p == scritto) continue;
                scritto = p;
                await using var s = scopes.CreateAsyncScope();
                var d = s.ServiceProvider.GetRequiredService<CorsoDbContext>();
                var j = await d.Lavorazioni.FirstOrDefaultAsync(x => x.Id == jobId);
                if (j is { Stato: StatoLavorazione.InCorso }) { j.Percentuale = p; await d.SaveChangesAsync(); }
            }
        });

        try
        {
            await EseguiAsync(jobId, lezioneId, p => Volatile.Write(ref progresso, p), ct);
            await ChiudiAsync(jobId, StatoLavorazione.Completata, null);
            log.LogInformation("Conversione completata per la lezione {Lezione}", lezioneId);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw; // spegnimento: la lavorazione resta InCorso e riparte al prossimo avvio
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Conversione fallita per la lezione {Lezione}", lezioneId);
            await ChiudiAsync(jobId, StatoLavorazione.Errore, ex.Message.Length > 1400 ? ex.Message[..1400] : ex.Message);
        }
        finally
        {
            fermaAggiornamenti.Cancel();
            try { await aggiorna; } catch { /* nessun effetto */ }
        }
        return true;
    }

    private async Task EseguiAsync(Guid jobId, Guid lezioneId, Action<int> progresso, CancellationToken ct)
    {
        string cartella;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CorsoDbContext>();
            var l = await db.Lezioni.AsNoTracking().FirstOrDefaultAsync(x => x.Id == lezioneId, ct)
                ?? throw new InvalidOperationException("La lezione è stata eliminata.");
            cartella = l.Cartella;
        }

        var lavoro = percorsi.LavoroDir(lezioneId);
        var sorgente = Directory.Exists(lavoro) ? Directory.GetFiles(lavoro, "sorgente.*").FirstOrDefault() : null;
        if (sorgente is null) throw new InvalidOperationException("Il file caricato non c'è più sul server: ricaricalo.");

        var probe = await tools.ProbeAsync(sorgente, ct);
        var tmp = percorsi.TmpVideo(jobId);
        var vecchio = percorsi.OldVideo(jobId);
        ContenutiService.TryDeleteDir(tmp);
        Directory.CreateDirectory(tmp);
        try
        {
            await tools.ConvertiHlsAsync(sorgente, tmp, probe, progresso, ct);

            var srt = Path.Combine(lavoro, "sottotitoli.srt");
            var haVtt = File.Exists(srt);
            if (haVtt) await File.WriteAllTextAsync(Path.Combine(tmp, "sottotitoli.vtt"), SrtToVtt.Convert(await File.ReadAllTextAsync(srt, ct)), new System.Text.UTF8Encoding(false), ct);

            // scambio: il nuovo video prende il posto del vecchio solo a conversione riuscita
            var finale = percorsi.VideoDir(cartella);
            if (Directory.Exists(finale)) Directory.Move(finale, vecchio);
            Directory.Move(tmp, finale);
            ContenutiService.TryDeleteDir(vecchio);

            // La copertina è una scelta di grafica: il fotogramma del video si estrae solo se richiesto, e non sovrascrive mai una copertina già presente.
            if (opts.Value.PosterDaVideo && !File.Exists(percorsi.PosterFile(cartella)))
            {
                var okPoster = await tools.EstraiPosterAsync(sorgente, probe.Duration, percorsi.PosterFile(cartella), ct);
                if (!okPoster) log.LogWarning("Poster non creato per la lezione {Lezione}", lezioneId);
            }

            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<CorsoDbContext>();
            var l = await db.Lezioni.FirstAsync(x => x.Id == lezioneId, ct);
            l.CartellaHls = cartella;
            l.DurataSecondi = (int)Math.Ceiling(probe.Duration);
            if (haVtt) l.FileSottotitoli = "sottotitoli.vtt";
            else if (!File.Exists(Path.Combine(finale, "sottotitoli.vtt"))) l.FileSottotitoli = null;
            l.ManifestHash = null;
            await db.SaveChangesAsync(ct);

            ContenutiService.TryDeleteDir(lavoro);
        }
        catch
        {
            ContenutiService.TryDeleteDir(tmp);
            if (Directory.Exists(vecchio) && !Directory.Exists(percorsi.VideoDir(cartella))) Directory.Move(vecchio, percorsi.VideoDir(cartella)); // ripristino
            throw;
        }
    }

    private async Task ChiudiAsync(Guid jobId, StatoLavorazione stato, string? messaggio)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CorsoDbContext>();
        var j = await db.Lavorazioni.FirstOrDefaultAsync(x => x.Id == jobId);
        if (j is null) return;
        j.Stato = stato; j.Messaggio = messaggio; j.FinitaIl = Adesso;
        if (stato == StatoLavorazione.Completata) j.Percentuale = 100;
        await db.SaveChangesAsync();
    }
}

/// <summary>Un solo lavoratore: le conversioni vanno una alla volta (ffmpeg usa già tutti i core).</summary>
public class ConversioneWorker(ConversioneService servizio, ILogger<ConversioneWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        try { await servizio.RiprendiInterrotteAsync(stop); }
        catch (Exception ex) { log.LogWarning(ex, "Impossibile riprendere le conversioni interrotte"); }

        while (!stop.IsCancellationRequested)
        {
            try
            {
                while (await servizio.ProcessaProssimaAsync(stop)) { }
                // si risveglia a ogni nuovo video, e comunque ogni 30 secondi per sicurezza
                await Task.WhenAny(ConversioneService.Segnale.WaitAsync(stop), Task.Delay(TimeSpan.FromSeconds(30), stop));
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                log.LogError(ex, "Errore nel lavoratore di conversione");
                try { await Task.Delay(TimeSpan.FromSeconds(10), stop); } catch (OperationCanceledException) { break; }
            }
        }
    }
}
