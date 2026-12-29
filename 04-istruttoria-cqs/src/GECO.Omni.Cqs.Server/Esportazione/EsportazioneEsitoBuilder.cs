using System.Text.Json;
using System.Text.RegularExpressions;
using GECO.Omni.Cqs.Server.Istruttorie;
using GECO.Omni.Cqs.Server.Registro;
using GECO.Omni.Istruttoria.Persistenza;
using GECO.Omni.Istruttoria.Persistenza.Modello;
using Microsoft.EntityFrameworkCore;

namespace GECO.Omni.Cqs.Server.Esportazione;

/// <summary>
/// Assembla la busta di esportazione completa (F3.6, ADR-06/ADR-07, <c>docs/api/esito-pratica.v1.schema.json</c>)
/// dalle entità già persistite da F3.1-F3.5 — quasi tutto il dato grezzo esiste già, il lavoro di
/// questo WP è nell'assemblaggio, non in una nuova estrazione. Due lacune dichiarate, non finte:
/// <see cref="ControlloEsportazioneDto"/> (sempre vuoto) e <see cref="PassaggioCalcoloDto"/> (sempre
/// vuoto) — vedi i commenti sui rispettivi tipi.
/// </summary>
public static class EsportazioneEsitoBuilder
{
    private static readonly Regex PatternImporto = new(@"^-?[0-9]+(\.[0-9]+)?$", RegexOptions.Compiled);

    /// <summary>
    /// <c>null</c> se la pratica non esiste per quel tenant, o se non c'è ancora un esito concluso —
    /// stesso contratto 404 di prima di questo WP. <paramref name="schemaDefinizione"/>: nessun campo
    /// di versione semantica esiste oggi su <c>DefinizioneFascicolo</c> — il numero di schema (§3.2)
    /// è il miglior proxy disponibile per <c>definizione.versione</c>, dichiarato, non una versione
    /// del prodotto/contenuto della definizione stessa.
    /// </summary>
    public static async Task<EsportazioneEsitoDto?> CostruisciAsync(IstruttoriaDbContext db, string tenantId, string praticaId, int? schemaDefinizione, CancellationToken ct)
    {
        var pratica = await db.Pratiche.Include(p => p.Documenti).FirstOrDefaultAsync(p => p.Id == praticaId && p.TenantId == tenantId, ct);
        if (pratica is null) return null;

        var ultimaEsecuzione = await db.Esecuzioni.Where(e => e.PraticaId == praticaId).OrderByDescending(e => e.Numero).FirstOrDefaultAsync(ct);
        if (ultimaEsecuzione is null) return null;
        var esitoEntita = await db.EsitiPratica.FirstOrDefaultAsync(e => e.EsecuzioneId == ultimaEsecuzione.Id, ct);
        if (esitoEntita is null) return null;

        var campiPerDocumento = (await db.CampiEstratti.Where(c => c.EsecuzioneId == ultimaEsecuzione.Id).ToListAsync(ct))
            .GroupBy(c => c.DocumentoId)
            .ToDictionary(g => g.Key, g => g.ToList());
        var passi = await db.EsitiPassi.Where(p => p.EsecuzioneId == ultimaEsecuzione.Id).ToListAsync(ct);

        // SQLite non traduce DateTimeOffset in ORDER BY (limite noto del provider, già documentato altrove in questo host) — ordina lato client.
        var correzioni = (await db.Correzioni.Where(c => c.PraticaId == praticaId).ToListAsync(ct)).OrderBy(c => c.Data).ToList();
        var decisione = (await db.Decisioni.Where(d => d.PraticaId == praticaId).ToListAsync(ct)).OrderByDescending(d => d.Data).FirstOrDefault();

        var impronta = string.IsNullOrEmpty(ultimaEsecuzione.ImprontaConfigurazioneJson)
            ? null
            : JsonSerializer.Deserialize<ImprontaConfigurazioneDto>(ultimaEsecuzione.ImprontaConfigurazioneJson, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower });

        return new EsportazioneEsitoDto(
            VersioneSchema: "1.0",
            PraticaId: pratica.Id,
            RiferimentoEsterno: pratica.RiferimentoEsterno,
            Tenant: pratica.TenantId,
            Definizione: new DefinizioneEsportazioneDto(
                pratica.DefinizioneId,
                schemaDefinizione?.ToString() ?? "sconosciuta",
                impronta?.ImprontaDefinizione ?? new string('0', 64)),
            Policy: new PolicyEsportazioneDto(
                impronta?.ImprontaPolicy is not null ? "policy cliente" : "nessuna policy cliente (default di prodotto)",
                impronta?.ImprontaPolicy ?? new string('0', 64)),
            Modello: new ModelloEsportazioneDto(
                impronta?.ProviderLlm ?? "nessuno",
                impronta?.ModelloLlm ?? "",
                Deployment: null,
                impronta?.ResidenzaDichiarata ?? "non dichiarata"),
            Variante: new VarianteEsportazioneDto(pratica.Variante, pratica.VarianteOrigine),
            DataIstruttoria: pratica.DataIstruttoria,
            Esecuzione: new EsecuzioneEsportazioneDto(
                ultimaEsecuzione.Id, ultimaEsecuzione.Numero, ultimaEsecuzione.Tipo,
                ultimaEsecuzione.AvviataIl, ultimaEsecuzione.ConclusaIl,
                impronta?.VersioneProdotto ?? "sconosciuta"),
            Documenti: pratica.Documenti.Where(d => d.Stato == "attivo").Select(d => CostruisciDocumento(d, campiPerDocumento)).ToList(),
            Controlli: [], // dichiarato: vedi ControlloEsportazioneDto
            Passi: passi.Select(CostruisciPasso).ToList(),
            Calcoli: CostruisciCalcoli(esitoEntita),
            Esito: CostruisciEsito(esitoEntita),
            Correzioni: correzioni.Select(c => new CorrezioneEsportazioneDto(
                c.DocumentoId ?? "", c.NomeCampo, c.ValoreOriginale, c.ValoreCorretto, c.Autore, c.Data, c.Motivazione, c.EsecuzioneRicalcoloId)).ToList(),
            Decisione: decisione is null ? null : new DecisioneEsportazioneDto(decisione.Esito, decisione.Autore, decisione.Data, decisione.Motivazione ?? "", decisione.EsecuzioneId));
    }

    private static DocumentoEsportazioneDto CostruisciDocumento(DocumentoEntity d, IReadOnlyDictionary<string, List<CampoEstrattoEntity>> campiPerDocumento)
    {
        var campi = campiPerDocumento.TryGetValue(d.Id, out var righe) ? righe : [];
        return new DocumentoEsportazioneDto(
            d.Id, d.TipoDocumentoId, d.TipoOrigine, d.NomeFile, d.Pagine,
            d.Sha256 ?? new string('0', 64), // documenti caricati prima di F3.6 non hanno lo sha256 — dichiarato, mai un valore inventato
            campi.Count > 0 ? "letto" : "non_elaborato", // nessun segnale distinto per "illeggibile" nella pipeline odierna — dichiarato
            MotivoIlleggibile: null,
            campi.Select(CostruisciCampo).ToList());
    }

    private static CampoEsportazioneDto CostruisciCampo(CampoEstrattoEntity c)
    {
        RiquadroEsportazioneDto? riquadro = c.X is not null && c.Y is not null && c.W is not null && c.H is not null
            ? new RiquadroEsportazioneDto(c.X.Value, c.Y.Value, c.W.Value, c.H.Value)
            : null;
        return new CampoEsportazioneDto(
            c.Nome, c.Valore,
            ValoreEstratto: null, // F3.6: non tracciato distintamente dal valore corrente per riga — dichiarato, vedi CLAUDE.md
            c.TestoOriginale,
            c.Confidenza ?? 0m,
            MappaStatoCampo(c.Stato),
            c.TipoFonte,
            c.Pagina, riquadro, c.MetodoLocalizzazione, c.Nota);
    }

    private static string MappaStatoCampo(string statoEnumName) => statoEnumName switch
    {
        "Presente" => "presente",
        "Assente" => "assente",
        "DaVerificare" => "da_verificare",
        "FormatoNonValido" => "formato_non_valido",
        _ => "assente", // difesa in profondità — non dovrebbe mai accadere, StatoCampo è un vocabolario chiuso
    };

    private static PassoEsportazioneDto CostruisciPasso(EsitoPassoEntity p)
    {
        string? motivo = null;
        if (!string.IsNullOrEmpty(p.DatiJson))
        {
            using var documento = JsonDocument.Parse(p.DatiJson);
            if (documento.RootElement.TryGetProperty("dettaglio", out var dettaglio) && dettaglio.ValueKind == JsonValueKind.String)
                motivo = dettaglio.GetString();
        }
        return new PassoEsportazioneDto(p.Passo, p.Stato, motivo, DurataMs: null); // durata non cronometrata in questo WP — dichiarato
    }

    /// <summary>
    /// Un solo calcolo sintetico dalle uscite numeriche dell'esito (oggi un solo calcolo è
    /// registrato nel prodotto, <c>quota-cedibile</c> — vedi <c>Program.cs</c>, <c>riferimentoQuotaCedibile</c>):
    /// <c>EsitiCalcoli</c> non è ancora popolato da nessun WP, quindi non c'è una fonte per-calcolo
    /// distinta — le uscite numeriche di <c>EsitoIstruttoria.Evidence</c> sono l'unico segnale
    /// disponibile oggi. Filtrate sul pattern <c>importo</c> dello schema (mai una stringa non
    /// numerica spacciata per un decimale) — ciò che non supera il filtro resta comunque visibile in
    /// <c>esito.cause</c> (ogni voce di evidenza vi confluisce, senza filtro).
    /// </summary>
    private static IReadOnlyList<CalcoloEsportazioneDto> CostruisciCalcoli(EsitoPraticaEntity esito)
    {
        var evidenza = DeserializzaEvidenza(esito.CauseJson);
        var uscite = evidenza.Where(e => PatternImporto.IsMatch(e.Valore)).ToDictionary(e => e.Chiave, e => e.Valore);
        return uscite.Count == 0 ? [] : [new CalcoloEsportazioneDto("quota-cedibile", [], uscite, null)];
    }

    private static EsitoEsportazioneDto CostruisciEsito(EsitoPraticaEntity esito) => new(
        MappaClasse(esito.Classe),
        esito.Titolo,
        esito.Motivazione,
        DeserializzaEvidenza(esito.CauseJson).Select(ACausa).ToList(),
        DeserializzaEvidenza(esito.SegnalazioniJson).Select(ACausa).ToList(),
        DeserializzaEvidenza(esito.InformazioniJson).Select(ACausa).ToList());

    private static CausaEsportazioneDto ACausa(EvidenzaDto e) => new(e.Chiave, Famiglia: null, Gravita: null, e.Valore, Riferimenti: []);

    /// <summary>
    /// <c>ClasseEsito</c> (Verde/Ambra/Rosso, libreria) è un vocabolario a 3 valori — lo schema di
    /// esportazione ne vuole 7, più fini. Non esiste oggi nella libreria un discriminatore che separi
    /// "ricarica_richiesta" da "verifica_rafforzata" da "integrazione" dentro Ambra, né
    /// "calcolo_sfavorevole" da "bloccato" dentro Rosso — una mappatura granulare richiederebbe una
    /// nuova capacità del motore generico (fuori scopo di questo WP). Questa mappatura sceglie il
    /// valore più generico e difendibile per ciascuna delle 3 classi — dichiarata, non presentata come
    /// una classificazione fine che non è. "errore_tecnico" non è mai prodotto da qui: un'esecuzione
    /// in errore non ha un EsitoPraticaEntity, l'endpoint risponde 404 prima di arrivare a questo punto.
    /// </summary>
    private static string MappaClasse(string classeEsito) => classeEsito switch
    {
        "Verde" => "proposta_di_delibera",
        "Ambra" => "integrazione",
        "Rosso" => "bloccato",
        _ => "errore_tecnico",
    };

    private static IReadOnlyList<EvidenzaDto> DeserializzaEvidenza(string? json) =>
        string.IsNullOrEmpty(json) ? [] : JsonSerializer.Deserialize<List<EvidenzaDto>>(json) ?? [];
}
