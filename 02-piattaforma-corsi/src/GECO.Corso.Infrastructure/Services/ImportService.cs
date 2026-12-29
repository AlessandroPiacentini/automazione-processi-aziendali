using System.Security.Cryptography;
using System.Text.Json;
using GECO.Corso.Domain.Entities;
using GECO.Corso.Domain.Enums;
using GECO.Corso.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace GECO.Corso.Infrastructure.Services;

public record ManifestRendition(string Name, int Height, int BitrateKbps);
public record ManifestHls(string Master, List<ManifestRendition>? Renditions, string? Sottotitoli);
public record ManifestAllegato(string File, string NomeVisualizzato, string NomeDownload, long Size, string? Sha256);
public record LessonManifest(
    string Numero, string? TitoloCartella, double? DurataSecondi, ManifestHls? Hls, List<ManifestAllegato>? Allegati);

public enum StatoImport { Nuova, Aggiornata, Invariata, Errore }

public record ImportRiga(string Numero, string? Titolo, StatoImport Stato, string? Dettaglio, bool PianoDaConfermare);

/// <summary>
/// Legge i manifest caricati dal tool sul PC (VideoRoot/&lt;n&gt;/manifest.json) e allinea il database.
/// Non tocca mai Titolo, PianoMinimo, Descrizione e Pubblicata di una lezione esistente.
/// </summary>
public class ImportService(CorsoDbContext db, IOptions<CorsoOptions> options, TimeProvider time)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly CorsoOptions _o = options.Value;

    private record Letto(string Numero, LessonManifest? Manifest, string? Hash, string? Errore);

    public async Task<List<ImportRiga>> ScanAsync(CancellationToken ct = default)
    {
        var righe = new List<ImportRiga>();
        foreach (var l in await LeggiTuttiAsync(ct))
            righe.Add(await ValutaAsync(l, ct));
        return righe.OrderBy(r => r.Numero, StringComparer.Ordinal).ToList();
    }

    public async Task<List<ImportRiga>> ApplyAsync(IEnumerable<string> numeri, CancellationToken ct = default)
    {
        var scelti = numeri.ToHashSet();
        var esito = new List<ImportRiga>();
        foreach (var l in (await LeggiTuttiAsync(ct)).Where(x => scelti.Contains(x.Numero)))
        {
            var riga = await ValutaAsync(l, ct);
            if (riga.Stato is StatoImport.Errore or StatoImport.Invariata) { esito.Add(riga); continue; }
            await ApplicaAsync(l.Manifest!, l.Hash!, ct);
            esito.Add(riga);
        }
        if (esito.Any(r => r.Stato is StatoImport.Nuova or StatoImport.Aggiornata))
        {
            db.Eventi.Add(Evento.Create(TipoEvento.ImportApplicato, Adesso(), dettaglio: string.Join(',', esito.Where(r => r.Stato is StatoImport.Nuova or StatoImport.Aggiornata).Select(r => r.Numero))));
            await db.SaveChangesAsync(ct);
        }
        return esito;
    }

    private DateTime Adesso() => time.GetUtcNow().UtcDateTime;

    private async Task<List<Letto>> LeggiTuttiAsync(CancellationToken ct)
    {
        var elenco = new List<Letto>();
        if (!Directory.Exists(_o.VideoRoot)) return elenco;
        foreach (var dir in Directory.EnumerateDirectories(_o.VideoRoot))
        {
            var numero = Path.GetFileName(dir);
            if (numero.StartsWith('.')) continue; // .incoming, .old-*
            var path = Path.Combine(dir, "manifest.json");
            if (!File.Exists(path)) continue;
            try
            {
                var bytes = await File.ReadAllBytesAsync(path, ct);
                var m = JsonSerializer.Deserialize<LessonManifest>(bytes, Json);
                if (m is null || m.Numero != numero) { elenco.Add(new Letto(numero, null, null, "manifest non valido o numero diverso dalla cartella")); continue; }
                elenco.Add(new Letto(numero, m, Convert.ToHexString(SHA256.HashData(bytes)), null));
            }
            catch (JsonException) { elenco.Add(new Letto(numero, null, null, "manifest.json illeggibile")); }
        }
        return elenco;
    }

    private async Task<ImportRiga> ValutaAsync(Letto l, CancellationToken ct)
    {
        if (l.Errore is not null) return new ImportRiga(l.Numero, null, StatoImport.Errore, l.Errore, false);
        var m = l.Manifest!;

        if (m.Hls is not null && !File.Exists(Path.Combine(_o.VideoRoot, m.Numero, m.Hls.Master)))
            return new ImportRiga(m.Numero, m.TitoloCartella, StatoImport.Errore, "manca master.m3u8", false);

        foreach (var a in m.Allegati ?? [])
        {
            var p = Path.Combine(_o.AllegatiRoot, m.Numero, a.File);
            if (!File.Exists(p)) return new ImportRiga(m.Numero, m.TitoloCartella, StatoImport.Errore, $"allegato mancante: {a.File}", false);
            if (new FileInfo(p).Length != a.Size) return new ImportRiga(m.Numero, m.TitoloCartella, StatoImport.Errore, $"allegato con dimensione diversa: {a.File}", false);
        }

        var esistente = await db.Lezioni.AsNoTracking().FirstOrDefaultAsync(x => x.Numero == m.Numero, ct);
        if (esistente is not null && esistente.Cartella != m.Numero)
            return new ImportRiga(m.Numero, esistente.Titolo, StatoImport.Errore,
                $"La lezione {m.Numero} ha file in una cartella diversa ({esistente.Cartella}): carica il video dal pannello.", false);
        if (esistente is null && await db.Lezioni.AnyAsync(x => x.Cartella == m.Numero, ct))
            return new ImportRiga(m.Numero, m.TitoloCartella, StatoImport.Errore,
                $"La cartella {m.Numero} appartiene a una lezione che è stata rinumerata o spostata: non si importa per non duplicarla.", false);
        if (esistente is null)
        {
            var codice = m.Numero[..Math.Max(0, m.Numero.IndexOf('.'))];
            if (!await db.Moduli.AnyAsync(x => x.Codice == codice, ct))
                return new ImportRiga(m.Numero, m.TitoloCartella, StatoImport.Errore, $"modulo '{codice}' sconosciuto", false);
            return new ImportRiga(m.Numero, m.TitoloCartella, StatoImport.Nuova, "lezione non in catalogo: creata come Avanzato, non pubblicata", true);
        }
        return new ImportRiga(m.Numero, esistente.Titolo,
            esistente.ManifestHash == l.Hash ? StatoImport.Invariata : StatoImport.Aggiornata, null, false);
    }

    private async Task ApplicaAsync(LessonManifest m, string hash, CancellationToken ct)
    {
        var lezione = await db.Lezioni.Include(x => x.Allegati).FirstOrDefaultAsync(x => x.Numero == m.Numero, ct);
        if (lezione is null)
        {
            var codice = m.Numero[..m.Numero.IndexOf('.')];
            var modulo = await db.Moduli.SingleAsync(x => x.Codice == codice, ct);
            var ordine = (await db.Lezioni.Where(x => x.ModuloId == modulo.Id).MaxAsync(x => (int?)x.Ordine, ct) ?? 0) + 1;
            lezione = Lezione.Create(modulo, m.Numero, m.TitoloCartella ?? m.Numero, Piano.Avanzato, ordine);
            db.Lezioni.Add(lezione);
        }

        // il tool scrive la durata come numero decimale (es. 573.8): arrotondo per eccesso per non tagliare la fine
        lezione.DurataSecondi = m.DurataSecondi is { } d ? (int)Math.Ceiling(d) : null;
        lezione.CartellaHls = m.Hls is null ? null : m.Numero;
        lezione.FileSottotitoli = m.Hls?.Sottotitoli;
        lezione.ManifestHash = hash;
        lezione.ImportataIl = Adesso();

        var attesi = (m.Allegati ?? []).ToDictionary(a => $"{m.Numero}/{a.File}");
        foreach (var vecchio in lezione.Allegati.Where(a => !attesi.ContainsKey(a.PercorsoRelativo)).ToList())
        {
            lezione.Allegati.Remove(vecchio);
            db.Allegati.Remove(vecchio);
        }

        var ord = 0;
        foreach (var (percorso, a) in attesi)
        {
            ord++;
            var presente = lezione.Allegati.FirstOrDefault(x => x.PercorsoRelativo == percorso);
            if (presente is null)
            {
                db.Allegati.Add(Allegato.Create(lezione.Id, a.NomeVisualizzato, a.NomeDownload, percorso, a.Size, ord));
            }
            else
            {
                presente.NomeVisualizzato = a.NomeVisualizzato;
                presente.NomeFileDownload = a.NomeDownload;
                presente.DimensioneByte = a.Size;
                presente.Ordine = ord;
            }
        }

        await db.SaveChangesAsync(ct);
    }
}
