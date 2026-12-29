using GECO.Omni.Cqs.Server.Correzioni;
using GECO.Omni.Cqs.Server.Registro;
using GECO.Omni.Istruttoria;
using GECO.Omni.Istruttoria.Core.Definizioni;
using GECO.Omni.Istruttoria.Core.Orchestrazione;
using GECO.Omni.Istruttoria.Persistenza;
using GECO.Omni.Istruttoria.Persistenza.Modello;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace GECO.Omni.Cqs.Server.Istruttorie;

/// <summary>
/// ADR-10: "esecuzioni in coda con un worker (<c>BackgroundService</c> + <c>Channel</c>, concorrenza
/// configurabile)". Un solo processo (POC): nessun lock sul database per più istanze — dichiarato in
/// <c>ServerOptions.ConcorrenzaWorker</c> (architettura §7, produzione multi-istanza, F4.x).
/// </summary>
public sealed class IstruttoriaWorker(
    IstruttoriaQueue coda,
    IServiceScopeFactory scopeFactory,
    IOptions<ServerOptions> opzioni,
    ILogger<IstruttoriaWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var concorrenza = Math.Max(1, opzioni.Value.ConcorrenzaWorker);
        using var limitatore = new SemaphoreSlim(concorrenza);

        await foreach (var job in coda.LeggiTuttiAsync(stoppingToken))
        {
            await limitatore.WaitAsync(stoppingToken);
            _ = EseguiJobAsync(job, stoppingToken).ContinueWith(t =>
            {
                if (t.IsFaulted)
                {
                    // Mai il valore estratto o il nominativo del fascicolo nel log (ADR-14) — solo
                    // identificatori e il tipo dell'eccezione, mai t.Exception.Message per intero (che
                    // potrebbe incorporare dati letti da un documento).
                    logger.LogError("Job {EsecuzioneId} fallito con eccezione non gestita: {Tipo}", job.EsecuzioneId, t.Exception?.GetBaseException().GetType().Name);
                }
                limitatore.Release();
            }, TaskScheduler.Default);
        }
    }

    private async Task EseguiJobAsync(IstruttoriaJob job, CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var sp = scope.ServiceProvider;
        var dbFactory = sp.GetRequiredService<IIstruttoriaDbContextFactory>();
        var definizioneStore = sp.GetRequiredService<FileSystemDefinizioneStore>();
        var archivio = sp.GetRequiredService<IArchivioDocumenti>();
        var estrattoreFactory = sp.GetRequiredService<IEstrattoreFactory>();
        var eventi = sp.GetRequiredService<EventiEsecuzioneStore>();
        var logScoped = sp.GetRequiredService<ILogger<IstruttoriaWorker>>();
        var registro = sp.GetRequiredService<RegistroPraticaTrail>();
        var repoRootProvider = sp.GetRequiredService<RepoRootProvider>();

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var pratica = await db.Pratiche.Include(p => p.Documenti).FirstOrDefaultAsync(p => p.Id == job.PraticaId && p.TenantId == job.TenantId, ct);
        var esecuzione = await db.Esecuzioni.FirstOrDefaultAsync(e => e.Id == job.EsecuzioneId, ct);
        if (pratica is null || esecuzione is null)
        {
            logScoped.LogError("Job {EsecuzioneId}: pratica o esecuzione non trovata (rimossa nel frattempo?).", job.EsecuzioneId);
            return;
        }

        // ADR-14: solo identificatori (tenant, pratica, esecuzione) — mai un valore di campo, un
        // nominativo o il contenuto di un documento.
        logScoped.LogInformation("Istruttoria avviata: tenant={TenantId} pratica={PraticaId} esecuzione={EsecuzioneId} ricalcolo={Ricalcolo}", job.TenantId, job.PraticaId, job.EsecuzioneId, job.Ricalcolo);
        // ADR-06: voce di registro per l'inizio dell'esecuzione — prima di ogni possibile fallimento.
        await registro.RegistraEsecuzioneAvviataAsync(pratica.Id, esecuzione.Id, esecuzione.Tipo, "sistema", ct);

        var definizione = await definizioneStore.OttieniAsync(pratica.DefinizioneId, ct);
        if (definizione is null)
        {
            await ConcludiConErroreAsync(db, pratica, esecuzione, registro, ct);
            return;
        }
        var policy = await definizioneStore.PolicyClienteAsync(pratica.DefinizioneId, ct);

        // ADR-07: impronta di configurazione, PRIMA di eseguire l'orchestratore — così resta registrata
        // anche se l'esecuzione fallisce più avanti. Salvata sia su EsecuzioneEntity (§6, interrogabile
        // insieme al resto della pratica) sia sul registro (come hash, mai il contenuto — ADR-06).
        var impronta = ImprontaConfigurazione.Calcola(
            repoRootProvider.Percorso, opzioni.Value.PercorsoDefinizioni, opzioni.Value.PercorsoCatalogo,
            pratica.DefinizioneId, policy, opzioni.Value.Llm.Provider, opzioni.Value.Llm.Model, opzioni.Value.Llm.ResidenzaDichiarata);
        var improntaJson = ImprontaConfigurazione.Serializza(impronta);
        esecuzione.ImprontaConfigurazioneJson = improntaJson;
        await db.SaveChangesAsync(ct);
        await registro.RegistraImprontaConfigurazioneAsync(pratica.Id, esecuzione.Id, improntaJson, "sistema", ct);

        // Registro dei calcoli di dominio (F2.8) — stesso principio della composition root della demo:
        // QuotaCedibileCalcoloDominio dipende dall'interfaccia, non dalla classe concreta (F2.11, bug
        // reale trovato dal vivo — vedi GECO.Omni/CLAUDE.md, sezione DemoRuntime).
        var calcolatori = sp.GetRequiredService<IReadOnlyDictionary<string, ICalcoloDominio>>();

        // Confine col motore generico (ADR-12): OrchestratoreIstruttoria chiama EstraiCampiAsync con
        // l'id di TIPO documento del fascicolo (IngressoDocumento(d.TipoDocumentoId, ...) più sotto),
        // non con l'id di entità del prodotto — il motore generico ragiona per tipo, non per istanza.
        // Le due mappe traducono fra le due convenzioni ai due punti di attraversamento: qui (tipo →
        // id reale, per rileggere lo storico persistito con l'id reale — vedi la persistenza di
        // CampiEstratti più sotto) e per il ricalcolo (id reale → tipo, per ricostruire ciò che
        // RicalcoloDocumentExtractor/CampiCatturandoDocumentExtractor si aspettano di ricevere/restituire).
        var documentoIdPerTipo = pratica.Documenti.Where(d => d.Stato == "attivo").ToDictionary(d => d.TipoDocumentoId, d => d.Id);
        var tipoPerDocumentoId = pratica.Documenti.Where(d => d.Stato == "attivo").ToDictionary(d => d.Id, d => d.TipoDocumentoId);

        IDefinizioneDocumentExtractor estrattoreDiBase;
        if (job.Ricalcolo)
        {
            // F3.3, ADR-05: mai IEstrattoreFactory qui — nessun canale verso il client LLM in questo
            // ramo, "senza chiamare il modello" è un fatto strutturale del codice, non una promessa.
            //
            // Bug reale trovato nel percorso di verifica manuale (F3.11): CampiEstratti.DocumentoId e
            // Correzioni.DocumentoId sono entrambi l'id REALE del documento (vedi la persistenza più
            // sotto e CorrezioniRepository), ma RicalcoloDocumentExtractor.EstraiCampiAsync riceve dal
            // motore generico l'id di TIPO — senza questa traduzione, sia il recupero dei campi base
            // sia (più gravemente) l'applicazione delle correzioni fallivano silenziosamente ad ogni
            // ricalcolo: `campiBase.TryGetValue(documentoId, ...)` e
            // `valoriCorretti.TryGetValue((documentoId, campo), ...)` confrontavano un id di tipo con
            // un id reale, non trovavano mai corrispondenza, e il ricalcolo restituiva sempre i campi
            // invariati. Risolto ri-chiavendo per tipo prima di passare a RicalcoloDocumentExtractor.
            var campiBase = ReChiavePerTipo(await CaricaUltimiCampiAsync(db, job.PraticaId, esecuzione.Id, ct), tipoPerDocumentoId);
            var correzioni = ReChiaveCorrezioniPerTipo(await CaricaCorrezioniCorrentiAsync(db, job.PraticaId, ct), tipoPerDocumentoId);
            estrattoreDiBase = new RicalcoloDocumentExtractor(campiBase, correzioni);
        }
        else
        {
            estrattoreDiBase = estrattoreFactory.Crea(definizione, policy);
        }

        var estrattoreCatturante = new CampiCatturandoDocumentExtractor(estrattoreDiBase);
        // F3.9 (ADR-15): nullo finché nessun provider è configurato (Program.cs lo registra solo con
        // Ambiente=demo + PepFittiziaAttiva) — l'orchestratore distingue già "nessun provider" da
        // "capacità non richiesta" e produce un "aml: non_eseguito" esplicito nel primo caso.
        var amlScreeningService = sp.GetService<GECO.Omni.Istruttoria.IAmlScreeningGenerico>();
        var orchestratore = new OrchestratoreIstruttoria(estrattoreCatturante, amlScreeningService: amlScreeningService);

        var documenti = pratica.Documenti
            .Where(d => d.Stato == "attivo")
            .Select(d => new IngressoDocumento(d.TipoDocumentoId, d.NomeFile, () =>
            {
                if (job.Ricalcolo)
                    return Stream.Null; // mai riletto: RicalcoloDocumentExtractor ignora il contenuto
                var stream = archivio.LeggiAsync(job.TenantId, job.PraticaId, d.Id, ct).GetAwaiter().GetResult();
                return stream ?? throw new InvalidOperationException($"Contenuto del documento '{d.Id}' non trovato in archivio.");
            }))
            .ToList();

        IstruttoriaConclusa? conclusa = null;
        // amlClienteId: il tenant è un id opaco per il provider (mai un nominativo — quello lo compone
        // l'orchestratore internamente da aml.campo_soggetto), sempre disponibile: passarlo sempre
        // (invece di null) fa dipendere "eseguito o non_eseguito" solo dal provider configurato, non
        // anche da questo parametro.
        await foreach (var evento in orchestratore.EseguiAsync(
            definizione, pratica.Id, pratica.TenantId, pratica.Variante, pratica.DataIstruttoria,
            documenti, policy, calcolatori, amlClienteId: job.TenantId, ct))
        {
            var (tipo, datiJson) = TraduciEvento(evento);
            await eventi.RegistraAsync(job.EsecuzioneId, tipo, datiJson, ct);

            // ADR-06: una voce per ogni passo — solo capacità+stato (pass/block), MAI il Dettaglio
            // testuale (potrebbe incorporare un valore letto da un documento).
            // F3.6 (esiti_passi, §6): la stessa tabella, popolata per la prima volta — qui, a
            // differenza del registro, il Dettaglio è atteso ("motivo" nell'esportazione: un
            // operatore autorizzato a leggere l'esito legge anche perché un passo ha bloccato).
            switch (evento)
            {
                case NodoConcluso nc:
                    await registro.RegistraPassoAsync(pratica.Id, esecuzione.Id, nc.Capacita, nc.Stato, ct);
                    db.EsitiPassi.Add(new EsitoPassoEntity
                    {
                        EsecuzioneId = esecuzione.Id,
                        Passo = nc.Capacita,
                        // "pass"/"block" sono entrambi un passo ESEGUITO — "block" è un esito, non un
                        // fallimento tecnico. "non_eseguito" (F3.9/ADR-15, es. AML senza provider) passa
                        // invece così com'è — è già il valore esatto che lo schema di esportazione vuole.
                        Stato = nc.Stato == "non_eseguito" ? "non_eseguito" : "eseguito",
                        DatiJson = System.Text.Json.JsonSerializer.Serialize(new { dettaglio = nc.Dettaglio }),
                    });
                    break;
                case ErroreTecnico et:
                    await registro.RegistraPassoAsync(pratica.Id, esecuzione.Id, et.Capacita, "errore", ct);
                    db.EsitiPassi.Add(new EsitoPassoEntity
                    {
                        EsecuzioneId = esecuzione.Id,
                        Passo = et.Capacita,
                        Stato = "errore",
                        DatiJson = System.Text.Json.JsonSerializer.Serialize(new { dettaglio = $"Errore tecnico: {et.Causa}" }),
                    });
                    break;
            }
            if (evento is IstruttoriaConclusa c)
                conclusa = c;
        }

        if (conclusa is null)
        {
            await ConcludiConErroreAsync(db, pratica, esecuzione, registro, ct);
            return;
        }

        // Storico dei campi di QUESTA esecuzione (§6, campi_estratti) — sia per un'estrazione reale sia
        // per un ricalcolo: il ricalcolo produce comunque una riga per campo, con lo stesso valore
        // corretto applicato, così lo storico resta completo esecuzione per esecuzione.
        //
        // Bug reale trovato nel percorso di verifica manuale (F3.11): CampiCatturandoDocumentExtractor
        // cattura per la chiave con cui l'orchestratore generico chiama EstraiCampiAsync — che qui è
        // TipoDocumentoId (riga 122, IngressoDocumento(d.TipoDocumentoId, ...): il motore generico
        // ragiona per tipo di documento del fascicolo, non per id di entità del prodotto), non
        // DocumentoEntity.Id. Scrivere quella chiave direttamente in CampoEstrattoEntity.DocumentoId
        // significa che EsportazioneEsitoBuilder.CostruisciDocumento (che indicizza per d.Id, l'id
        // reale del documento) non trova mai corrispondenza — ogni documento esportato risultava
        // "non_elaborato" con campi[] sempre vuoto, indipendentemente dal fatto che l'estrazione fosse
        // riuscita. Risolto traducendo la chiave qui, al confine col motore generico (ADR-12), con
        // l'assunzione — già valida altrove nel prodotto (DocumentoEntity.SostituisceDocumentoId: un
        // solo documento "attivo" per tipo per pratica) — che un tipo attivo mappi un solo documento.
        // (documentoIdPerTipo calcolata più sopra, prima della diramazione ricalcolo/estrazione reale.)
        foreach (var (tipoDocumentoId, campi) in estrattoreCatturante.CampiPerDocumento)
        {
            if (!documentoIdPerTipo.TryGetValue(tipoDocumentoId, out var documentoId))
                continue; // difensivo: nessun documento attivo per questo tipo — non dovrebbe accadere, mai un id inventato
            foreach (var campo in campi)
            {
                db.CampiEstratti.Add(new CampoEstrattoEntity
                {
                    Id = 0, // generato dal database (ValueGeneratedOnAdd, Istruttoria.Persistenza) — required solo a livello C#
                    EsecuzioneId = esecuzione.Id,
                    DocumentoId = documentoId,
                    Nome = campo.Nome,
                    Valore = campo.Valore,
                    TestoOriginale = campo.Provenienza.TestoSorgente,
                    Confidenza = (decimal)campo.Confidence,
                    Stato = campo.Stato.ToString(),
                    GravitaValidatore = campo.GravitaValidatore,
                    Nota = campo.Nota,
                    TipoFonte = "documento",
                });
            }
        }

        db.EsitiPratica.Add(new EsitoPraticaEntity
        {
            EsecuzioneId = esecuzione.Id,
            Classe = conclusa.Esito.Cls.ToString(),
            Titolo = conclusa.Esito.Title,
            Motivazione = conclusa.Esito.Reason,
            CauseJson = System.Text.Json.JsonSerializer.Serialize(conclusa.Esito.Evidence),
            SegnalazioniJson = System.Text.Json.JsonSerializer.Serialize(conclusa.Esito.Segnalazioni),
            InformazioniJson = System.Text.Json.JsonSerializer.Serialize(conclusa.Esito.Informazioni),
        });
        esecuzione.Stato = "conclusa";
        esecuzione.ConclusaIl = DateTimeOffset.UtcNow;
        pratica.Stato = StatoPraticaValori.InRevisione;
        pratica.VersioneRiga++;
        await db.SaveChangesAsync(ct);

        await eventi.RegistraAsync(job.EsecuzioneId, "fine", "{}", ct);
        // ADR-14: la classe dell'esito (verde/ambra/rosso) non è un dato personale — è un id di
        // vocabolario chiuso (ClasseEsito), mai un valore letto da un documento.
        logScoped.LogInformation("Istruttoria conclusa: esecuzione={EsecuzioneId} classe={Classe}", job.EsecuzioneId, conclusa.Esito.Cls);
        await registro.RegistraEsecuzioneConclusaAsync(pratica.Id, esecuzione.Id, conclusa.Esito.Cls.ToString(), ct);
    }

    /// <summary>I campi dell'ultima esecuzione conclusa della pratica prima di quella corrente — la base su cui applicare le correzioni per un ricalcolo.</summary>
    private static async Task<IReadOnlyDictionary<string, IReadOnlyList<CampoEstrattoGenerico>>> CaricaUltimiCampiAsync(IstruttoriaDbContext db, string praticaId, string esecuzioneCorrenteId, CancellationToken ct)
    {
        var ultimaEsecuzione = await db.Esecuzioni
            .Where(e => e.PraticaId == praticaId && e.Id != esecuzioneCorrenteId && e.Stato == "conclusa")
            .OrderByDescending(e => e.Numero)
            .FirstOrDefaultAsync(ct);
        if (ultimaEsecuzione is null)
            return new Dictionary<string, IReadOnlyList<CampoEstrattoGenerico>>();

        var righe = await db.CampiEstratti.Where(c => c.EsecuzioneId == ultimaEsecuzione.Id).ToListAsync(ct);
        return righe
            .GroupBy(r => r.DocumentoId)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<CampoEstrattoGenerico>)g.Select(r => new CampoEstrattoGenerico(
                    r.Nome, r.Valore, (double)(r.Confidenza ?? 0),
                    new Provenienza(r.DocumentoId, null, r.TestoOriginale),
                    r.Nota,
                    Enum.TryParse<StatoCampo>(r.Stato, out var stato) ? stato : StatoCampo.Presente,
                    r.GravitaValidatore)).ToList());
    }

    /// <summary>L'ultima correzione per ciascuna coppia (documento, campo) della pratica — le correzioni sono cumulative, la più recente vince.</summary>
    private static async Task<IReadOnlyDictionary<(string DocumentoId, string Campo), string>> CaricaCorrezioniCorrentiAsync(IstruttoriaDbContext db, string praticaId, CancellationToken ct)
    {
        // SQLite (provider EF Core) non traduce alcuna espressione DateTimeOffset in ORDER BY — ordina lato client.
        var correzioni = (await db.Correzioni.Where(c => c.PraticaId == praticaId).ToListAsync(ct)).OrderBy(c => c.Data).ToList();
        var risultato = new Dictionary<(string, string), string>();
        foreach (var correzione in correzioni)
            risultato[(correzione.DocumentoId ?? "", correzione.NomeCampo)] = correzione.ValoreCorretto;
        return risultato;
    }

    /// <summary>Ri-chiave <paramref name="campiBase"/> (id reale del documento, come persistito in
    /// <c>CampiEstratti</c>) per id di TIPO documento — la convenzione che <see cref="RicalcoloDocumentExtractor"/>
    /// riceve dal motore generico (vedi il commento sul confine, più sopra). Un documento della
    /// precedente esecuzione che non è più "attivo" (sostituito) resta silenziosamente escluso — non
    /// c'è un tipo corrente a cui riattaccarlo, e i suoi campi non devono comunque sopravvivere a una
    /// sostituzione del documento.</summary>
    private static IReadOnlyDictionary<string, IReadOnlyList<CampoEstrattoGenerico>> ReChiavePerTipo(
        IReadOnlyDictionary<string, IReadOnlyList<CampoEstrattoGenerico>> campiBase,
        IReadOnlyDictionary<string, string> tipoPerDocumentoId)
    {
        var risultato = new Dictionary<string, IReadOnlyList<CampoEstrattoGenerico>>();
        foreach (var (documentoId, campi) in campiBase)
            if (tipoPerDocumentoId.TryGetValue(documentoId, out var tipo))
                risultato[tipo] = campi;
        return risultato;
    }

    /// <summary>Stessa traduzione di <see cref="ReChiavePerTipo"/>, per il dizionario delle correzioni.</summary>
    private static IReadOnlyDictionary<(string DocumentoId, string Campo), string> ReChiaveCorrezioniPerTipo(
        IReadOnlyDictionary<(string DocumentoId, string Campo), string> correzioni,
        IReadOnlyDictionary<string, string> tipoPerDocumentoId)
    {
        var risultato = new Dictionary<(string, string), string>();
        foreach (var ((documentoId, campo), valore) in correzioni)
            if (tipoPerDocumentoId.TryGetValue(documentoId, out var tipo))
                risultato[(tipo, campo)] = valore;
        return risultato;
    }

    private static async Task ConcludiConErroreAsync(IstruttoriaDbContext db, PraticaEntity pratica, EsecuzioneEntity esecuzione, RegistroPraticaTrail registro, CancellationToken ct)
    {
        esecuzione.Stato = "errore";
        esecuzione.ConclusaIl = DateTimeOffset.UtcNow;
        pratica.Stato = StatoPraticaValori.Errore;
        pratica.VersioneRiga++;
        await db.SaveChangesAsync(ct);
        await registro.RegistraEsecuzioneConclusaAsync(pratica.Id, esecuzione.Id, "errore", ct);
    }

    private static (string Tipo, string DatiJson) TraduciEvento(EventoIstruttoria evento) => evento switch
    {
        NodoAvviato n => ("stage", System.Text.Json.JsonSerializer.Serialize(new { capacita = n.Capacita, stato = "work" })),
        NodoConcluso n => ("stage", System.Text.Json.JsonSerializer.Serialize(new { capacita = n.Capacita, stato = n.Stato, dettaglio = n.Dettaglio })),
        ErroreTecnico e => ("stage", System.Text.Json.JsonSerializer.Serialize(new { capacita = e.Capacita, stato = "block", dettaglio = $"Errore tecnico: {e.Causa}" })),
        IstruttoriaConclusa c => ("esito", System.Text.Json.JsonSerializer.Serialize(new { classe = c.Esito.Cls.ToString(), titolo = c.Esito.Title })),
        _ => ("sconosciuto", "{}"),
    };
}
