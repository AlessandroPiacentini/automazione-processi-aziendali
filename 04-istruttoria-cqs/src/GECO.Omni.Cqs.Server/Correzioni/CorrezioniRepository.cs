using GECO.Omni.Cqs.Server.Errori;
using GECO.Omni.Cqs.Server.Istruttorie;
using GECO.Omni.Cqs.Server.Registro;
using GECO.Omni.Istruttoria.Persistenza;
using GECO.Omni.Istruttoria.Persistenza.Modello;
using Microsoft.EntityFrameworkCore;

namespace GECO.Omni.Cqs.Server.Correzioni;

/// <summary>Esito di una richiesta di correzione — un solo tipo di ritorno per tutti gli esiti possibili, l'endpoint lo traduce nello status HTTP giusto.</summary>
public sealed record RisultatoCorrezione(int Status, string? Codice, string? Dettaglio, string? EsecuzioneId);

/// <summary>ADR-05 (F3.3): una correzione è un fatto immutabile, mai una sovrascrittura del valore estratto — innesca sempre un'esecuzione di ricalcolo.</summary>
public sealed class CorrezioniRepository(IIstruttoriaDbContextFactory dbFactory, IstruttoriaQueue coda, RegistroPraticaTrail registro)
{
    private const int MotivazioneLunghezzaMinima = 5;

    public async Task<RisultatoCorrezione> CorreggiAsync(string tenantId, string praticaId, CreaCorrezioneRequest richiesta, string autore, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(richiesta.Motivazione) || richiesta.Motivazione.Trim().Length < MotivazioneLunghezzaMinima)
        {
            return new RisultatoCorrezione(StatusCodes.Status422UnprocessableEntity, CodiceErrore.MotivazioneObbligatoria,
                $"La motivazione è obbligatoria e deve avere almeno {MotivazioneLunghezzaMinima} caratteri.", null);
        }
        if (string.IsNullOrWhiteSpace(richiesta.DocumentoId) || string.IsNullOrWhiteSpace(richiesta.Campo))
            return new RisultatoCorrezione(StatusCodes.Status400BadRequest, CodiceErrore.CorpoNonValido, "'documento_id' e 'campo' sono obbligatori.", null);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var pratica = await db.Pratiche.FirstOrDefaultAsync(p => p.Id == praticaId && p.TenantId == tenantId, ct);
        if (pratica is null)
            return new RisultatoCorrezione(StatusCodes.Status404NotFound, CodiceErrore.PraticaNonTrovata, $"Pratica '{praticaId}' non trovata.", null);
        if (pratica.Stato != StatoPraticaValori.InRevisione)
        {
            return new RisultatoCorrezione(StatusCodes.Status409Conflict, CodiceErrore.PraticaNonInRevisione,
                $"Una correzione è ammessa solo in stato 'in-revisione' (pratica in '{pratica.Stato}').", null);
        }

        var valoreOriginale = await ValoreEffettivoAsync(db, praticaId, richiesta.DocumentoId, richiesta.Campo, ct);

        var numeroPrecedente = await db.Esecuzioni.Where(e => e.PraticaId == praticaId).Select(e => (int?)e.Numero).MaxAsync(ct) ?? 0;
        var esecuzione = new EsecuzioneEntity
        {
            Id = Guid.NewGuid().ToString("N"),
            PraticaId = praticaId,
            Numero = numeroPrecedente + 1,
            Tipo = "ricalcolo",
            Motivo = richiesta.Motivazione,
            AvviataIl = DateTimeOffset.UtcNow,
            Stato = "in-coda",
        };
        db.Esecuzioni.Add(esecuzione);

        var correzione = new CorrezioneEntity
        {
            Id = 0, // generato dal database (ValueGeneratedOnAdd, Istruttoria.Persistenza) — required solo a livello C#
            PraticaId = praticaId,
            DocumentoId = richiesta.DocumentoId,
            NomeCampo = richiesta.Campo,
            ValoreOriginale = valoreOriginale,
            ValoreCorretto = richiesta.Valore,
            Motivazione = richiesta.Motivazione,
            Autore = autore,
            Data = DateTimeOffset.UtcNow,
            EsecuzioneRicalcoloId = esecuzione.Id,
        };
        db.Correzioni.Add(correzione);

        pratica.Stato = StatoPraticaValori.InElaborazione;
        pratica.VersioneRiga++;
        await db.SaveChangesAsync(ct);

        // ADR-06: voce di registro per la correzione — solo documento+campo (identificativi), mai
        // ValoreOriginale/ValoreCorretto/Motivazione.
        await registro.RegistraCorrezioneAsync(praticaId, correzione.Id, correzione.DocumentoId, correzione.NomeCampo, autore, ct);

        await coda.AccodaAsync(new IstruttoriaJob(tenantId, praticaId, esecuzione.Id, Ricalcolo: true), ct);
        return new RisultatoCorrezione(StatusCodes.Status202Accepted, null, null, esecuzione.Id);
    }

    public async Task<(bool PraticaTrovata, IReadOnlyList<CorrezioneDto> Correzioni)> ElencaAsync(string tenantId, string praticaId, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var pratica = await db.Pratiche.FirstOrDefaultAsync(p => p.Id == praticaId && p.TenantId == tenantId, ct);
        if (pratica is null)
            return (false, []);

        // SQLite (provider EF Core) non traduce alcuna espressione DateTimeOffset in ORDER BY — vedi
        // la stessa nota in PraticaRepository.ElencaAsync. Ordina lato client dopo aver materializzato.
        var righe = (await db.Correzioni.Where(c => c.PraticaId == praticaId).ToListAsync(ct)).OrderBy(c => c.Data).ToList();
        var dto = righe.Select(r => new CorrezioneDto(r.Id, r.DocumentoId, r.NomeCampo, r.ValoreOriginale, r.ValoreCorretto, r.Motivazione, r.Autore, r.Data)).ToList();
        return (true, dto);
    }

    /// <summary>Il valore effettivo di un campo (ADR-05): l'ultima correzione se esiste, altrimenti l'ultimo valore estratto.</summary>
    private static async Task<string?> ValoreEffettivoAsync(IstruttoriaDbContext db, string praticaId, string documentoId, string campo, CancellationToken ct)
    {
        var ultimaCorrezione = (await db.Correzioni
            .Where(c => c.PraticaId == praticaId && c.DocumentoId == documentoId && c.NomeCampo == campo)
            .ToListAsync(ct))
            .OrderByDescending(c => c.Data)
            .FirstOrDefault();
        if (ultimaCorrezione is not null)
            return ultimaCorrezione.ValoreCorretto;

        var ultimaEsecuzione = await db.Esecuzioni
            .Where(e => e.PraticaId == praticaId && e.Stato == "conclusa")
            .OrderByDescending(e => e.Numero)
            .FirstOrDefaultAsync(ct);
        if (ultimaEsecuzione is null)
            return null;

        var riga = await db.CampiEstratti
            .Where(c => c.EsecuzioneId == ultimaEsecuzione.Id && c.DocumentoId == documentoId && c.Nome == campo)
            .FirstOrDefaultAsync(ct);
        return riga?.Valore;
    }
}
