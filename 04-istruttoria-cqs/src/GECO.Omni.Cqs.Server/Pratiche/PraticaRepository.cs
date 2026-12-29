using GECO.Omni.Istruttoria.Persistenza;
using GECO.Omni.Istruttoria.Persistenza.Modello;
using Microsoft.EntityFrameworkCore;

namespace GECO.Omni.Cqs.Server.Pratiche;

/// <summary>
/// Ciclo di vita della pratica (stato, elenco, CRUD documenti-metadati) — parla direttamente a
/// <see cref="IstruttoriaDbContext"/> (via <see cref="IIstruttoriaDbContextFactory"/>), non a
/// <c>IPraticaGenericaStore"/>: quella porta serve al motore per leggere/scrivere <c>PraticaGenerica</c>
/// (campi correnti), non espone stato/ruoli/audit che sono concetti del PRODOTTO (ADR-12 — "host,
/// autenticazione, API... → prodotto"), non della libreria generica.
/// </summary>
public sealed class PraticaRepository(IIstruttoriaDbContextFactory dbFactory)
{
    public async Task<PraticaDto> CreaAsync(string tenantId, CreaPraticaRequest richiesta, string autore, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var entita = new PraticaEntity
        {
            Id = Guid.NewGuid().ToString("N"),
            TenantId = tenantId,
            DefinizioneId = richiesta.DefinizioneId,
            Variante = richiesta.Variante ?? "",
            VarianteOrigine = richiesta.Variante is null ? "dedotta" : "confermata",
            DataIstruttoria = richiesta.DataIstruttoria ?? DateOnly.FromDateTime(DateTime.UtcNow),
            RiferimentoEsterno = richiesta.RiferimentoEsterno,
            Stato = StatoPraticaValori.Bozza,
            CreataIl = DateTimeOffset.UtcNow,
            CreataDa = autore,
        };
        db.Pratiche.Add(entita);
        await db.SaveChangesAsync(ct);
        return AModello(entita);
    }

    public async Task<PraticaDto?> OttieniAsync(string tenantId, string praticaId, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var entita = await CaricaAsync(db, tenantId, praticaId, ct);
        return entita is null ? null : AModello(entita);
    }

    public async Task<(IReadOnlyList<PraticaDto> Pratiche, string? CursoreSuccessivo)> ElencaAsync(
        string tenantId, string? stato, DateOnly? dal, DateOnly? al, string? riferimentoEsterno, int limite, int scarto, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var query = db.Pratiche.Where(p => p.TenantId == tenantId).AsQueryable();
        if (stato is not null) query = query.Where(p => p.Stato == stato);
        if (dal is not null) query = query.Where(p => p.DataIstruttoria >= dal.Value);
        if (al is not null) query = query.Where(p => p.DataIstruttoria <= al.Value);
        if (riferimentoEsterno is not null) query = query.Where(p => p.RiferimentoEsterno == riferimentoEsterno);

        // SQLite (provider EF Core) non traduce nessuna espressione su DateTimeOffset in ORDER BY —
        // limite noto del provider, non di EF Core in generale (PostgreSQL non ne soffrirebbe). Per un
        // elenco di scala POC, materializzare i candidati e ordinare/paginare lato client è una
        // semplificazione onesta, non un aggiramento silenzioso: dichiarata qui e nel rapporto del WP.
        var candidati = await query.Include(p => p.Documenti).ToListAsync(ct);
        var ordinati = candidati.OrderByDescending(p => p.CreataIl).ThenBy(p => p.Id).ToList();
        var pagina = ordinati.Skip(scarto).Take(limite + 1).ToList();

        var haAltro = pagina.Count > limite;
        var risultato = pagina.Take(limite).Select(AModello).ToList();
        var cursoreSuccessivo = haAltro ? (scarto + limite).ToString() : null;
        return (risultato, cursoreSuccessivo);
    }

    /// <summary>Solo in <c>bozza</c>/<c>in-revisione</c> (docs/architettura/api-integrazione.md §3.2) — restituisce <c>null</c> se non modificabile, distinto da "non trovata" (chi chiama lo traduce in 409, non 404).</summary>
    public async Task<PraticaDto?> AggiornaAsync(string tenantId, string praticaId, AggiornaPraticaRequest richiesta, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var entita = await CaricaAsync(db, tenantId, praticaId, ct);
        if (entita is null) return null;
        if (entita.Stato is not (StatoPraticaValori.Bozza or StatoPraticaValori.InRevisione)) return null;

        if (richiesta.Variante is { } v) { entita.Variante = v; entita.VarianteOrigine = "confermata"; }
        if (richiesta.DataIstruttoria is { } d) entita.DataIstruttoria = d;
        if (richiesta.RiferimentoEsterno is { } r) entita.RiferimentoEsterno = r;
        entita.VersioneRiga++;
        await db.SaveChangesAsync(ct);
        return AModello(entita);
    }

    public async Task<bool> ImpostaStatoAsync(string tenantId, string praticaId, string nuovoStato, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var entita = await CaricaAsync(db, tenantId, praticaId, ct);
        if (entita is null) return false;
        entita.Stato = nuovoStato;
        entita.VersioneRiga++;
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> CancellaAsync(string tenantId, string praticaId, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var entita = await CaricaAsync(db, tenantId, praticaId, ct);
        if (entita is null) return false;
        // Soft delete (§3.2: "cancellazione soft -> purge secondo retention") — la purge reale è fuori
        // dallo scopo di F3.2, dichiarato: qui solo il cambio di stato.
        entita.Stato = StatoPraticaValori.Cancellata;
        entita.VersioneRiga++;
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<DocumentoEntity?> AggiungiDocumentoAsync(string tenantId, string praticaId, string tipoDocumentoId, string nomeFile, string formato, string sha256, string autore, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var pratica = await CaricaAsync(db, tenantId, praticaId, ct);
        if (pratica is null) return null;

        var documento = new DocumentoEntity
        {
            Id = Guid.NewGuid().ToString("N"), // opaco (F2.9): mai derivato dal nome file
            PraticaId = pratica.Id,
            TipoDocumentoId = tipoDocumentoId,
            TipoOrigine = "confermato", // F3.2: nessun classificatore live collegato — dichiarato, vedi rapporto
            NomeFile = nomeFile,
            Formato = formato,
            Sha256 = sha256, // F3.6: esito-pratica.v1.schema.json richiede documenti[].sha256 (pattern esadecimale, mai null)
            RifArchivio = "", // valorizzato sotto, dopo aver generato l'Id
            Stato = "attivo",
            CaricatoIl = DateTimeOffset.UtcNow,
            CaricatoDa = autore,
        };
        documento.RifArchivio = documento.Id;
        db.Documenti.Add(documento);
        pratica.VersioneRiga++;
        await db.SaveChangesAsync(ct);
        return documento;
    }

    public async Task<DocumentoEntity?> OttieniDocumentoAsync(string tenantId, string praticaId, string documentoId, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var pratica = await CaricaAsync(db, tenantId, praticaId, ct);
        return pratica?.Documenti.FirstOrDefault(d => d.Id == documentoId);
    }

    public async Task<bool> RimuoviDocumentoAsync(string tenantId, string praticaId, string documentoId, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var pratica = await CaricaAsync(db, tenantId, praticaId, ct);
        if (pratica is null || pratica.Stato != StatoPraticaValori.Bozza) return false;
        var documento = pratica.Documenti.FirstOrDefault(d => d.Id == documentoId);
        if (documento is null) return false;
        db.Documenti.Remove(documento);
        pratica.VersioneRiga++;
        await db.SaveChangesAsync(ct);
        return true;
    }

    private static async Task<PraticaEntity?> CaricaAsync(IstruttoriaDbContext db, string tenantId, string praticaId, CancellationToken ct) =>
        await db.Pratiche.Include(p => p.Documenti).FirstOrDefaultAsync(p => p.TenantId == tenantId && p.Id == praticaId, ct);

    private static PraticaDto AModello(PraticaEntity e) => new(
        e.Id, e.TenantId, e.RiferimentoEsterno, e.DefinizioneId, e.Variante, e.VarianteOrigine,
        e.DataIstruttoria, e.Stato, e.CreataIl, e.CreataDa,
        e.Documenti.Where(d => d.Stato == "attivo").Select(d => new DocumentoDto(
            d.Id, d.TipoDocumentoId, d.TipoOrigine, d.ClassificazioneConfidenza, d.NomeFile, d.Formato, d.Stato, d.CaricatoIl))
            .ToList());
}
