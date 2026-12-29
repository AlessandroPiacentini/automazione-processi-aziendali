using GECO.Omni.Cqs.Server.Errori;
using GECO.Omni.Cqs.Server.Registro;
using GECO.Omni.Istruttoria.Persistenza;
using GECO.Omni.Istruttoria.Persistenza.Modello;
using Microsoft.EntityFrameworkCore;

namespace GECO.Omni.Cqs.Server.Decisioni;

public sealed record RisultatoDecisione(int Status, string? Codice, string? Dettaglio, DecisioneDto? Decisione);

/// <summary>
/// ADR-13 (regola d'oro): il sistema non decide mai — questa è SEMPRE la decisione di una persona
/// autenticata, mai prodotta dal motore. §3.4/§4: "VerificaRafforzata" solo <c>approvatore</c> — vedi
/// <see cref="EProvaVerificaRafforzata"/>. Lo screening AML gira solo con <c>Ambiente=demo</c> e la
/// lista fittizia attiva; altrimenti questo ramo non si attiva.
/// </summary>
public sealed class DecisioniRepository(IIstruttoriaDbContextFactory dbFactory, RegistroPraticaTrail registro)
{
    public async Task<RisultatoDecisione> DecidiAsync(string tenantId, string praticaId, CreaDecisioneRequest richiesta, string autore, string ruolo, CancellationToken ct)
    {
        if (!EsitoDecisioneValori.Tutti.Contains(richiesta.Esito))
        {
            return new RisultatoDecisione(StatusCodes.Status422UnprocessableEntity, CodiceErrore.EsitoDecisioneNonValido,
                $"'{richiesta.Esito}' non è un esito ammesso — valori: {string.Join(", ", EsitoDecisioneValori.Tutti)}.", null);
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var pratica = await db.Pratiche.FirstOrDefaultAsync(p => p.Id == praticaId && p.TenantId == tenantId, ct);
        if (pratica is null)
            return new RisultatoDecisione(StatusCodes.Status404NotFound, CodiceErrore.PraticaNonTrovata, $"Pratica '{praticaId}' non trovata.", null);
        if (pratica.Stato != StatoPraticaValori.InRevisione)
        {
            return new RisultatoDecisione(StatusCodes.Status409Conflict, CodiceErrore.PraticaNonInRevisione,
                $"Una decisione è ammessa solo in stato 'in-revisione' (pratica in '{pratica.Stato}').", null);
        }

        var ultimaEsecuzione = (await db.Esecuzioni.Where(e => e.PraticaId == praticaId && e.Stato == "conclusa").ToListAsync(ct))
            .OrderByDescending(e => e.Numero).FirstOrDefault();
        if (ultimaEsecuzione is null)
            return new RisultatoDecisione(StatusCodes.Status409Conflict, CodiceErrore.NessunEsitoDaDecidere, "Nessuna istruttoria conclusa su cui decidere.", null);

        var esitoPratica = await db.EsitiPratica.FirstOrDefaultAsync(e => e.EsecuzioneId == ultimaEsecuzione.Id, ct);
        if (EProvaVerificaRafforzata(esitoPratica) && ruolo != Sicurezza.RuoloValori.Approvatore)
        {
            return new RisultatoDecisione(StatusCodes.Status403Forbidden, CodiceErrore.VerificaRafforzataSoloApprovatore,
                "Questa pratica richiede verifica rafforzata — solo un approvatore può deciderla.", null);
        }

        var decisione = new DecisioneEntity
        {
            Id = Guid.NewGuid().ToString("N"),
            PraticaId = praticaId,
            EsecuzioneId = ultimaEsecuzione.Id,
            Esito = richiesta.Esito,
            Motivazione = richiesta.Motivazione,
            Autore = autore,
            Data = DateTimeOffset.UtcNow,
        };
        db.Decisioni.Add(decisione);

        // Architettura §6: "una pratica Decisa non si modifica più" — stato terminale, nessuna
        // correzione/istruttoria ulteriore è ammessa da qui in poi (entrambe richiedono in-revisione).
        pratica.Stato = StatoPraticaValori.Decisa;
        pratica.VersioneRiga++;
        await db.SaveChangesAsync(ct);

        // ADR-06: voce di registro per la decisione — solo l'esito (vocabolario chiuso), mai la Motivazione testuale.
        await registro.RegistraDecisioneAsync(praticaId, decisione.Id, decisione.Esito, autore, ct);

        return new RisultatoDecisione(StatusCodes.Status201Created, null, null,
            new DecisioneDto(decisione.Id, decisione.EsecuzioneId, decisione.Esito, decisione.Motivazione, decisione.Autore, decisione.Data));
    }

    public async Task<(bool PraticaTrovata, IReadOnlyList<DecisioneDto> Decisioni)> ElencaAsync(string tenantId, string praticaId, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var pratica = await db.Pratiche.FirstOrDefaultAsync(p => p.Id == praticaId && p.TenantId == tenantId, ct);
        if (pratica is null)
            return (false, []);

        var righe = (await db.Decisioni.Where(d => d.PraticaId == praticaId).ToListAsync(ct)).OrderBy(d => d.Data).ToList();
        return (true, righe.Select(d => new DecisioneDto(d.Id, d.EsecuzioneId, d.Esito, d.Motivazione, d.Autore, d.Data)).ToList());
    }

    /// <summary>
    /// Proxy euristico per "VerificaRafforzata" (§3.4/§4): cerca un titolo/motivazione che nomini
    /// esplicitamente PEP, antiriciclaggio o verifica rafforzata, non un campo strutturato (che non
    /// esiste ancora in <see cref="EsitoPraticaEntity"/>). Lo screening AML gira solo con
    /// <c>Ambiente=demo</c> e la lista fittizia attiva. Interna (non privata) perché
    /// <c>DecisioniTests</c> la verifica in isolamento.
    /// </summary>
    internal static bool EProvaVerificaRafforzata(EsitoPraticaEntity? esito)
    {
        if (esito is null) return false;
        var testo = $"{esito.Titolo} {esito.Motivazione}".ToLowerInvariant();
        return testo.Contains("pep") || testo.Contains("antiriciclaggio") || testo.Contains("verifica rafforzata");
    }
}
