using System.Text.RegularExpressions;
using GECO.Corso.Domain.Entities;
using GECO.Corso.Domain.Enums;
using GECO.Corso.Import;
using GECO.Corso.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace GECO.Corso.Infrastructure.Content;

public record Esito(bool Ok, string? Errore = null)
{
    public static Esito Bene() => new(true);
    public static Esito Male(string errore) => new(false, errore);
}

public record AllegatoVista(Guid Id, string Nome, string NomeDownload, long Dimensione);
public record LavorazioneVista(Guid Id, StatoLavorazione Stato, int Percentuale, string? Messaggio, string NomeFile, long DimensioneByte);

public record LezioneContenuto(
    Guid Id, string Numero, string Titolo, string? Descrizione, Piano PianoMinimo, bool Pubblicata, int Ordine,
    string Cartella, bool HaVideo, int? DurataSecondi, bool HaSottotitoli, bool HaPoster,
    List<AllegatoVista> Allegati, LavorazioneVista? Lavorazione);

public record ModuloContenuto(Guid Id, string Codice, string Titolo, int Ordine, List<LezioneContenuto> Lezioni, string? Copertina = null);

/// <summary>
/// Gestione dei contenuti dal pannello admin: moduli, lezioni, allegati. Ogni operazione apre il proprio scope
/// (le pagine admin vivono in un circuito lungo). Il numero della lezione è solo l'etichetta: i file stanno
/// sotto la sua cartella, che non cambia quando si rinumera o si sposta.
/// </summary>
public partial class ContenutiService(IServiceScopeFactory scopes, IOptions<CorsoOptions> opts, PercorsiLezione percorsi, TimeProvider time)
{
    public static readonly string[] EstensioniVideo = [".mp4", ".mov", ".m4v", ".mkv", ".webm", ".avi"];
    public static readonly string[] EstensioniAllegati = [".pdf", ".zip", ".docx", ".xlsx", ".pptx", ".txt", ".md", ".png", ".jpg", ".jpeg", ".csv", ".json"];
    public const long MaxAllegatoByte = 200L * 1024 * 1024;
    public const long MaxSottotitoliByte = 5L * 1024 * 1024;
    public const long MaxCopertinaByte = 8L * 1024 * 1024;
    public static readonly string[] EstensioniCopertina = [".jpg", ".jpeg", ".png", ".webp"];

    [GeneratedRegex(@"^[0-9A-Za-z]{1,6}$")]
    private static partial Regex CodiceModulo();

    private DateTime Adesso => time.GetUtcNow().UtcDateTime;

    private async Task<T> InScopeAsync<T>(Func<CorsoDbContext, Task<T>> f)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await f(scope.ServiceProvider.GetRequiredService<CorsoDbContext>());
    }

    // ---------------------------------------------------------------- lettura

    public Task<List<ModuloContenuto>> ElencoAsync() => InScopeAsync(async db =>
    {
        var moduli = await db.Moduli.AsNoTracking().Include(m => m.Lezioni).ThenInclude(l => l.Allegati).OrderBy(m => m.Ordine).ToListAsync();
        var lav = await db.Lavorazioni.AsNoTracking().OrderByDescending(l => l.CreataIl).ToListAsync();
        var ultima = lav.GroupBy(l => l.LezioneId).ToDictionary(g => g.Key, g => g.First());

        return moduli.Select(m => new ModuloContenuto(m.Id, m.Codice, m.Titolo, m.Ordine,
            m.Lezioni.OrderBy(l => l.Ordine).Select(l =>
            {
                ultima.TryGetValue(l.Id, out var j);
                // una conversione già completata non si mostra: il video è "pronto"
                var vista = j is null || j.Stato == StatoLavorazione.Completata ? null
                    : new LavorazioneVista(j.Id, j.Stato, j.Percentuale, j.Messaggio, j.NomeFile, j.DimensioneByte);
                return new LezioneContenuto(l.Id, l.Numero, l.Titolo, l.Descrizione, l.PianoMinimo, l.Pubblicata, l.Ordine,
                    l.Cartella, l.HaVideo, l.DurataSecondi, !string.IsNullOrEmpty(l.FileSottotitoli),
                    File.Exists(SafePoster(l.Cartella)),
                    l.Allegati.OrderBy(a => a.Ordine).Select(a => new AllegatoVista(a.Id, a.NomeVisualizzato, a.NomeFileDownload, a.DimensioneByte)).ToList(),
                    vista);
            }).ToList(), m.Copertina)).ToList();
    });

    private string SafePoster(string cartella) { try { return percorsi.PosterFile(cartella); } catch { return ""; } }

    // ---------------------------------------------------------------- moduli

    public Task<Esito> CreaModuloAsync(string codice, string titolo) => InScopeAsync(async db =>
    {
        codice = (codice ?? "").Trim(); titolo = (titolo ?? "").Trim();
        if (!CodiceModulo().IsMatch(codice)) return Esito.Male("Il codice del modulo è una sigla di 1–6 lettere o numeri (es. 7 o ADV).");
        if (titolo.Length == 0) return Esito.Male("Scrivi il titolo del modulo.");
        if (await db.Moduli.AnyAsync(m => m.Codice == codice)) return Esito.Male($"Esiste già un modulo con codice {codice}.");
        var ordine = (await db.Moduli.MaxAsync(m => (int?)m.Ordine) ?? 0) + 1;
        db.Moduli.Add(Modulo.Create(codice, titolo, ordine));
        await db.SaveChangesAsync();
        return Esito.Bene();
    });

    /// <summary>Se cambia il codice, rinumera le lezioni del modulo (2.3 → 7.3): le cartelle dei file non si toccano.</summary>
    public Task<Esito> ModificaModuloAsync(Guid id, string codice, string titolo) => InScopeAsync(async db =>
    {
        codice = (codice ?? "").Trim(); titolo = (titolo ?? "").Trim();
        if (!CodiceModulo().IsMatch(codice)) return Esito.Male("Il codice del modulo è una sigla di 1–6 lettere o numeri.");
        if (titolo.Length == 0) return Esito.Male("Scrivi il titolo del modulo.");
        var m = await db.Moduli.Include(x => x.Lezioni).FirstOrDefaultAsync(x => x.Id == id);
        if (m is null) return Esito.Male("Modulo non trovato.");
        if (m.Codice != codice)
        {
            if (await db.Moduli.AnyAsync(x => x.Codice == codice && x.Id != id)) return Esito.Male($"Esiste già un modulo con codice {codice}.");
            var nuovi = m.Lezioni.ToDictionary(l => l.Id, l => codice + "." + l.Numero[(l.Numero.IndexOf('.') + 1)..]);
            var occupati = await db.Lezioni.Where(l => l.ModuloId != id).Select(l => l.Numero).ToListAsync();
            if (nuovi.Values.Any(occupati.Contains)) return Esito.Male("Rinumerando le lezioni si creerebbero numeri già usati.");
            foreach (var l in m.Lezioni) l.ImpostaNumero(nuovi[l.Id]);
            m.ImpostaCodice(codice);
        }
        m.Titolo = titolo;
        await db.SaveChangesAsync();
        return Esito.Bene();
    });

    public Task<Esito> SpostaModuloAsync(Guid id, int direzione) => InScopeAsync(async db =>
    {
        var moduli = await db.Moduli.OrderBy(m => m.Ordine).ToListAsync();
        var i = moduli.FindIndex(m => m.Id == id);
        var j = i + Math.Sign(direzione);
        if (i < 0 || j < 0 || j >= moduli.Count) return Esito.Bene();
        (moduli[i], moduli[j]) = (moduli[j], moduli[i]);
        for (var k = 0; k < moduli.Count; k++) moduli[k].Ordine = k + 1; // ordini sempre distinti e consecutivi
        await db.SaveChangesAsync();
        return Esito.Bene();
    });

    /// <summary>Carica la copertina del modulo (jpg, png o webp, fino a 8 MB). Il tipo si controlla sui primi byte, non sull'estensione.</summary>
    public async Task<Esito> SalvaCopertinaAsync(Guid moduloId, string nomeOriginale, Stream contenuto)
    {
        var ext = Path.GetExtension(nomeOriginale ?? "").ToLowerInvariant();
        if (!EstensioniCopertina.Contains(ext)) return Esito.Male("La copertina deve essere un'immagine JPG, PNG o WebP.");

        using var ms = new MemoryStream();
        try { await CopiaConLimiteAsync(contenuto, ms, MaxCopertinaByte); }
        catch (InvalidDataException) { return Esito.Male($"L'immagine supera il limite di {MaxCopertinaByte / 1024 / 1024} MB."); }
        var b = ms.ToArray();
        if (b.Length == 0) return Esito.Male("Il file è vuoto.");
        var tipo = TipoImmagine(b);
        if (tipo is null) return Esito.Male("Il file non è un'immagine JPG, PNG o WebP valida.");

        var nome = Guid.NewGuid().ToString("N")[..12] + tipo;   // nome nuovo a ogni caricamento: il browser non tiene la vecchia
        var dest = percorsi.CopertinaFile(nome);
        string? vecchia = null;
        var esito = await InScopeAsync(async db =>
        {
            var m = await db.Moduli.FirstOrDefaultAsync(x => x.Id == moduloId);
            if (m is null) return Esito.Male("Modulo non trovato.");
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            await File.WriteAllBytesAsync(dest, b);
            vecchia = m.Copertina;
            m.ImpostaCopertina(nome);
            await db.SaveChangesAsync();
            return Esito.Bene();
        });
        if (esito.Ok && vecchia is not null && PercorsiLezione.CopertinaOk(vecchia)) TryDeleteFile(percorsi.CopertinaFile(vecchia));
        return esito;
    }

    public Task<Esito> RimuoviCopertinaAsync(Guid moduloId) => InScopeAsync(async db =>
    {
        var m = await db.Moduli.FirstOrDefaultAsync(x => x.Id == moduloId);
        if (m is null) return Esito.Male("Modulo non trovato.");
        var vecchia = m.Copertina;
        m.ImpostaCopertina(null);
        await db.SaveChangesAsync();
        if (vecchia is not null && PercorsiLezione.CopertinaOk(vecchia)) TryDeleteFile(percorsi.CopertinaFile(vecchia));
        return Esito.Bene();
    });

    private static string? TipoImmagine(byte[] b)
    {
        if (b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return ".jpg";
        if (b.Length > 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) return ".png";
        if (b.Length > 12 && b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F' && b[8] == 'W' && b[9] == 'E' && b[10] == 'B' && b[11] == 'P') return ".webp";
        return null;
    }

    /// <summary>Copertina di una lezione: è il poster (anteprima nell'elenco, sfondo del banner "Riprendi da qui", immagine del video prima del play). Solo JPEG.</summary>
    public async Task<Esito> SalvaCopertinaLezioneAsync(Guid lezioneId, string nomeOriginale, Stream contenuto)
    {
        var ext = Path.GetExtension(nomeOriginale ?? "").ToLowerInvariant();
        if (ext is not (".jpg" or ".jpeg")) return Esito.Male("La copertina della lezione deve essere un file JPG.");

        using var ms = new MemoryStream();
        try { await CopiaConLimiteAsync(contenuto, ms, MaxCopertinaByte); }
        catch (InvalidDataException) { return Esito.Male($"L'immagine supera il limite di {MaxCopertinaByte / 1024 / 1024} MB."); }
        var b = ms.ToArray();
        if (b.Length < 4 || b[0] != 0xFF || b[1] != 0xD8 || b[2] != 0xFF) return Esito.Male("Il file non è un'immagine JPG valida.");

        return await InScopeAsync(async db =>
        {
            var l = await db.Lezioni.AsNoTracking().FirstOrDefaultAsync(x => x.Id == lezioneId);
            if (l is null) return Esito.Male("Lezione non trovata.");
            var dest = percorsi.PosterFile(l.Cartella);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            var tmp = dest + ".nuovo";
            await File.WriteAllBytesAsync(tmp, b);
            File.Move(tmp, dest, overwrite: true);
            return Esito.Bene();
        });
    }

    public Task<Esito> RimuoviCopertinaLezioneAsync(Guid lezioneId) => InScopeAsync(async db =>
    {
        var l = await db.Lezioni.AsNoTracking().FirstOrDefaultAsync(x => x.Id == lezioneId);
        if (l is null) return Esito.Male("Lezione non trovata.");
        TryDeleteFile(percorsi.PosterFile(l.Cartella));
        return Esito.Bene();
    });

    public async Task<Esito> EliminaModuloAsync(Guid id, bool conLezioni)
    {
        var ids = await InScopeAsync(async db => await db.Lezioni.Where(l => l.ModuloId == id).Select(l => l.Id).ToListAsync());
        if (ids.Count > 0 && !conLezioni) return Esito.Male("Il modulo contiene delle lezioni: eliminale prima, oppure conferma l'eliminazione di tutto.");
        foreach (var lid in ids)
        {
            var r = await EliminaLezioneAsync(lid);
            if (!r.Ok) return r;
        }
        return await InScopeAsync(async db =>
        {
            var m = await db.Moduli.FirstOrDefaultAsync(x => x.Id == id);
            if (m is null) return Esito.Bene();
            var cop = m.Copertina;
            db.Moduli.Remove(m);
            await db.SaveChangesAsync();
            if (cop is not null && PercorsiLezione.CopertinaOk(cop)) TryDeleteFile(percorsi.CopertinaFile(cop));
            return Esito.Bene();
        });
    }

    // ---------------------------------------------------------------- lezioni

    public Task<Esito> CreaLezioneAsync(Guid moduloId, string titolo, Piano piano) => InScopeAsync(async db =>
    {
        titolo = (titolo ?? "").Trim();
        if (titolo.Length == 0) return Esito.Male("Scrivi il titolo della lezione.");
        var m = await db.Moduli.FirstOrDefaultAsync(x => x.Id == moduloId);
        if (m is null) return Esito.Male("Modulo non trovato.");
        var numero = await ProssimoNumeroAsync(db, m);
        var ordine = (await db.Lezioni.Where(l => l.ModuloId == moduloId).MaxAsync(l => (int?)l.Ordine) ?? 0) + 1;
        db.Lezioni.Add(Lezione.CreaDaPannello(m, numero, titolo, piano, ordine));
        await db.SaveChangesAsync();
        return Esito.Bene();
    });

    private static async Task<string> ProssimoNumeroAsync(CorsoDbContext db, Modulo m)
    {
        var usati = (await db.Lezioni.Where(l => l.Numero.StartsWith(m.Codice + ".")).Select(l => l.Numero).ToListAsync())
            .Select(n => int.TryParse(n[(m.Codice.Length + 1)..], out var k) ? k : 0);
        return $"{m.Codice}.{(usati.DefaultIfEmpty(0).Max()) + 1}";
    }

    public Task<Esito> ModificaLezioneAsync(Guid id, string numero, string titolo, string? descrizione, Piano piano, bool pubblicata) => InScopeAsync(async db =>
    {
        titolo = (titolo ?? "").Trim(); numero = (numero ?? "").Trim();
        if (titolo.Length == 0) return Esito.Male("Il titolo non può essere vuoto.");
        var l = await db.Lezioni.Include(x => x.Modulo).FirstOrDefaultAsync(x => x.Id == id);
        if (l is null) return Esito.Male("Lezione non trovata.");
        if (numero != l.Numero)
        {
            if (!Regex.IsMatch(numero, @"^[0-9A-Za-z]{1,6}\.\d{1,3}$")) return Esito.Male("Il numero ha la forma modulo.numero, per esempio 2.5.");
            if (!numero.StartsWith(l.Modulo!.Codice + ".")) return Esito.Male($"Il numero deve iniziare con il codice del modulo ({l.Modulo.Codice}.). Per cambiare modulo usa «Sposta in un altro modulo».");
            if (await db.Lezioni.AnyAsync(x => x.Numero == numero && x.Id != id)) return Esito.Male($"Il numero {numero} è già usato.");
            l.ImpostaNumero(numero);
        }
        l.Titolo = titolo;
        l.Descrizione = string.IsNullOrWhiteSpace(descrizione) ? null : descrizione.Trim();
        l.PianoMinimo = piano;
        l.Pubblicata = pubblicata;
        await db.SaveChangesAsync();
        return Esito.Bene();
    });

    public Task<Esito> ImpostaPubblicataAsync(Guid id, bool pubblicata) => InScopeAsync(async db =>
    {
        var l = await db.Lezioni.FirstOrDefaultAsync(x => x.Id == id);
        if (l is null) return Esito.Male("Lezione non trovata.");
        l.Pubblicata = pubblicata;
        await db.SaveChangesAsync();
        return Esito.Bene();
    });

    public Task<Esito> ImpostaPianoAsync(Guid id, Piano piano) => InScopeAsync(async db =>
    {
        var l = await db.Lezioni.FirstOrDefaultAsync(x => x.Id == id);
        if (l is null) return Esito.Male("Lezione non trovata.");
        l.PianoMinimo = piano;
        await db.SaveChangesAsync();
        return Esito.Bene();
    });

    public Task<Esito> SpostaLezioneAsync(Guid id, int direzione) => InScopeAsync(async db =>
    {
        var l = await db.Lezioni.FirstOrDefaultAsync(x => x.Id == id);
        if (l is null) return Esito.Male("Lezione non trovata.");
        var gruppo = await db.Lezioni.Where(x => x.ModuloId == l.ModuloId).OrderBy(x => x.Ordine).ThenBy(x => x.Numero).ToListAsync();
        var i = gruppo.FindIndex(x => x.Id == id);
        var j = i + Math.Sign(direzione);
        if (j < 0 || j >= gruppo.Count) return Esito.Bene();
        (gruppo[i], gruppo[j]) = (gruppo[j], gruppo[i]);
        for (var k = 0; k < gruppo.Count; k++) gruppo[k].Ordine = k + 1;
        await db.SaveChangesAsync();
        return Esito.Bene();
    });

    /// <summary>Sposta la lezione in coda a un altro modulo e le dà il prossimo numero libero di quel modulo.</summary>
    public Task<Esito> SpostaInModuloAsync(Guid id, Guid moduloId) => InScopeAsync(async db =>
    {
        var l = await db.Lezioni.FirstOrDefaultAsync(x => x.Id == id);
        var m = await db.Moduli.FirstOrDefaultAsync(x => x.Id == moduloId);
        if (l is null || m is null) return Esito.Male("Lezione o modulo non trovati.");
        if (l.ModuloId == moduloId) return Esito.Bene();
        l.ImpostaNumero(await ProssimoNumeroAsync(db, m));
        l.Ordine = (await db.Lezioni.Where(x => x.ModuloId == moduloId).MaxAsync(x => (int?)x.Ordine) ?? 0) + 1;
        l.SpostaIn(m);
        await db.SaveChangesAsync();
        return Esito.Bene();
    });

    public async Task<Esito> EliminaLezioneAsync(Guid id)
    {
        string? cartella = null;
        var esito = await InScopeAsync(async db =>
        {
            var l = await db.Lezioni.FirstOrDefaultAsync(x => x.Id == id);
            if (l is null) return Esito.Bene();
            if (await db.Lavorazioni.AnyAsync(j => j.LezioneId == id && (j.Stato == StatoLavorazione.InCoda || j.Stato == StatoLavorazione.InCorso)))
                return Esito.Male("C'è una conversione video in corso per questa lezione: aspetta che finisca.");
            cartella = l.Cartella;
            db.Lezioni.Remove(l); // allegati, avanzamenti e lavorazioni vanno via a cascata
            await db.SaveChangesAsync();
            return Esito.Bene();
        });
        if (!esito.Ok || cartella is null) return esito;

        // File: dopo il database (se il database fallisce non si perde nulla). Errori di disco non bloccano l'eliminazione.
        foreach (var p in new[] { percorsi.VideoDir(cartella), percorsi.AllegatiDir(cartella), percorsi.LavoroDir(id) })
            TryDeleteDir(p);
        TryDeleteFile(percorsi.PosterFile(cartella));
        return Esito.Bene();
    }

    // ---------------------------------------------------------------- allegati

    public async Task<Esito> AggiungiAllegatoAsync(Guid lezioneId, string nomeOriginale, Stream contenuto)
    {
        nomeOriginale = Path.GetFileName((nomeOriginale ?? "").Replace('\\', '/'));
        var ext = Path.GetExtension(nomeOriginale).ToLowerInvariant();
        if (!EstensioniAllegati.Contains(ext)) return Esito.Male($"Tipo di file non ammesso ({ext}). Ammessi: {string.Join(", ", EstensioniAllegati)}.");

        string cartella; int ordine; string slug;
        var pre = await InScopeAsync(async db =>
        {
            var l = await db.Lezioni.AsNoTracking().FirstOrDefaultAsync(x => x.Id == lezioneId);
            if (l is null) return ((string?)null, 0, "");
            var nomi = await db.Allegati.Where(a => a.LezioneId == lezioneId).Select(a => a.PercorsoRelativo).ToListAsync();
            var ord = (await db.Allegati.Where(a => a.LezioneId == lezioneId).MaxAsync(a => (int?)a.Ordine) ?? 0) + 1;
            var s = Slugifier.SlugFileName(nomeOriginale);
            var n = 2;
            while (nomi.Contains($"{l.Cartella}/{s}")) s = $"{Path.GetFileNameWithoutExtension(Slugifier.SlugFileName(nomeOriginale))}-{n++}{ext}";
            return (l.Cartella, ord, s);
        });
        if (pre.Item1 is null) return Esito.Male("Lezione non trovata.");
        (cartella, ordine, slug) = (pre.Item1, pre.Item2, pre.Item3);

        var dest = percorsi.AllegatoFile(cartella, slug);
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        long scritti;
        try
        {
            await using (var fs = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None))
                scritti = await CopiaConLimiteAsync(contenuto, fs, MaxAllegatoByte);
        }
        catch (InvalidDataException)
        {
            TryDeleteFile(dest);
            return Esito.Male($"Il file supera il limite di {MaxAllegatoByte / 1024 / 1024} MB.");
        }
        if (scritti == 0) { TryDeleteFile(dest); return Esito.Male("Il file è vuoto."); }

        return await InScopeAsync(async db =>
        {
            db.Allegati.Add(Allegato.Create(lezioneId, Path.GetFileNameWithoutExtension(nomeOriginale), nomeOriginale, $"{cartella}/{slug}", scritti, ordine));
            await db.SaveChangesAsync();
            return Esito.Bene();
        });
    }

    public Task<Esito> RinominaAllegatoAsync(Guid id, string nome) => InScopeAsync(async db =>
    {
        nome = (nome ?? "").Trim();
        if (nome.Length == 0) return Esito.Male("Il nome non può essere vuoto.");
        var a = await db.Allegati.FirstOrDefaultAsync(x => x.Id == id);
        if (a is null) return Esito.Male("Allegato non trovato.");
        a.NomeVisualizzato = nome;
        await db.SaveChangesAsync();
        return Esito.Bene();
    });

    public async Task<Esito> EliminaAllegatoAsync(Guid id)
    {
        string? percorso = null;
        var e = await InScopeAsync(async db =>
        {
            var a = await db.Allegati.FirstOrDefaultAsync(x => x.Id == id);
            if (a is null) return Esito.Bene();
            percorso = a.PercorsoRelativo;
            db.Allegati.Remove(a);
            await db.SaveChangesAsync();
            return Esito.Bene();
        });
        if (percorso is not null)
        {
            var p = VideoPathGuardAllegato(percorso);
            if (p is not null) TryDeleteFile(p);
        }
        return e;
    }

    private string? VideoPathGuardAllegato(string relativo)
        => GECO.Corso.Infrastructure.Video.VideoPathGuard.RisolviAllegato(opts.Value.AllegatiRoot, relativo);

    // ---------------------------------------------------------------- sottotitoli

    /// <summary>Converte l'srt in vtt. Se la lezione ha già il video lo applica subito, altrimenti lo tiene per la conversione.</summary>
    public async Task<Esito> SalvaSottotitoliAsync(Guid lezioneId, Stream srt)
    {
        string testo;
        using (var ms = new MemoryStream())
        {
            try { await CopiaConLimiteAsync(srt, ms, MaxSottotitoliByte); }
            catch (InvalidDataException) { return Esito.Male("Il file dei sottotitoli è troppo grande."); }
            testo = System.Text.Encoding.UTF8.GetString(ms.ToArray());
        }
        if (!testo.Contains("-->")) return Esito.Male("Non sembra un file di sottotitoli .srt valido.");

        var info = await InScopeAsync(async db =>
        {
            var l = await db.Lezioni.AsNoTracking().FirstOrDefaultAsync(x => x.Id == lezioneId);
            return l is null ? ((string?)null, false) : (l.Cartella, l.HaVideo);
        });
        if (info.Item1 is null) return Esito.Male("Lezione non trovata.");

        if (info.Item2)
        {
            var vtt = percorsi.VideoDir(info.Item1);
            await File.WriteAllTextAsync(Path.Combine(vtt, "sottotitoli.vtt"), SrtToVtt.Convert(testo), new System.Text.UTF8Encoding(false));
            return await InScopeAsync(async db =>
            {
                (await db.Lezioni.FirstAsync(x => x.Id == lezioneId)).FileSottotitoli = "sottotitoli.vtt";
                await db.SaveChangesAsync();
                return Esito.Bene();
            });
        }
        var lavoro = percorsi.LavoroDir(lezioneId);
        Directory.CreateDirectory(lavoro);
        await File.WriteAllTextAsync(Path.Combine(lavoro, "sottotitoli.srt"), testo, new System.Text.UTF8Encoding(false));
        return Esito.Bene();
    }

    // ---------------------------------------------------------------- utilità

    internal static async Task<long> CopiaConLimiteAsync(Stream da, Stream a, long max, CancellationToken ct = default)
    {
        var buf = new byte[81920];
        long tot = 0;
        int n;
        while ((n = await da.ReadAsync(buf, ct)) > 0)
        {
            tot += n;
            if (tot > max) throw new InvalidDataException("Troppo grande.");
            await a.WriteAsync(buf.AsMemory(0, n), ct);
        }
        return tot;
    }

    internal static void TryDeleteDir(string p) { try { if (Directory.Exists(p)) Directory.Delete(p, true); } catch { /* disco: non blocca */ } }
    internal static void TryDeleteFile(string p) { try { if (File.Exists(p)) File.Delete(p); } catch { /* disco: non blocca */ } }
}
