using System.Runtime.CompilerServices;
using GECO.Omni.Abstractions;
using GECO.Omni.Istruttoria.Core.Esito;
using GECO.Omni.Istruttoria.Core.Motori;
using GECO.Omni.Judge;

namespace GECO.Omni.Istruttoria.Core.Orchestrazione;

/// <summary>
/// Un documento in ingresso per <see cref="OrchestratoreIstruttoria"/>. <paramref name="DocumentoId"/>
/// già noto (kebab-case, id in <c>definizione.Documenti</c>) salta la classificazione (0 chiamate) —
/// <c>null</c> la esegue (nome file, poi contenuto in fallback, <see cref="IDefinizioneDocumentTypeClassifier"/>).
/// Un documento non riconosciuto (classificazione <c>null</c>, o <paramref name="DocumentoId"/> passato
/// che non esiste nella definizione) è escluso dalla pratica, mai un'eccezione.
/// </summary>
public sealed record IngressoDocumento(string? DocumentoId, string NomeFile, Func<Stream> ApriContenuto);

/// <summary>
/// F2.5 (22/09, ADR-01) — orchestratore deterministico: <b>l'ordine dei passi lo decide questo codice
/// in base alla definizione, non il modello</b>. A differenza del flusso ad agente (<c>AgentOrchestrator</c>
/// + i 7 <c>IAgentTool</c> di <c>Istruttoria.Tools</c>, dove un LLM sceglie quali tool chiamare e quando),
/// qui i passi tipizzati (F2.3, <c>Istruttoria.Abstractions/Passi/</c>) sono chiamati direttamente, nello
/// stesso ordine per ogni esecuzione. <b>Esegue sempre tutti i passi possibili e riporta tutte le cause</b>
/// ("esito uno, cause tutte", D1.3/Punto 3): un documento illeggibile o un campo a formato non valido
/// non fermano gli altri passi — <see cref="Esito.DerivatoreEsito"/> aggrega tutto alla fine. Rispetta
/// <c>aml.attivo</c>/<c>giudice.attivo</c> (i passi corrispondenti non vengono nemmeno chiamati, coerente
/// con "capacità omessa non emette eventi", spec §4.4).
///
/// <para>
/// <b>Deviazione dichiarata dal testo di 07</b>: la classificazione documento-per-contenuto è supportata
/// (<see cref="IDefinizioneDocumentTypeClassifier"/>, opzionale) ma il chiamante può saltarla passando
/// <see cref="IngressoDocumento.DocumentoId"/> già risolto — la stessa scelta che il corpus di test fa da
/// sempre (nome file sempre combaciante, "0 classificazioni per contenuto", <c>Cqs.Parita.Tests/ParityTests.cs</c>).
/// Non duplica qui la logica di caricamento upload (<c>AnteprimaCaricamento</c>, host-specifica).
/// </para>
///
/// <para>
/// <b>La doppia lettura (D12) sparisce per costruzione</b>: ogni documento passa da
/// <see cref="PassoEstrazione"/> esattamente una volta per esecuzione (un solo <c>Task</c> per
/// documento, nessuna ripresa che rilegge). Il contatore di chiamate di un client fake (criterio F2.5.3)
/// lo verifica: documenti + classificazioni per contenuto + (1 se giudice attivo).
/// </para>
/// </summary>
public sealed class OrchestratoreIstruttoria(
    IDefinizioneDocumentExtractor estrattore,
    IDefinizioneDocumentTypeClassifier? classificatore = null,
    IAmlScreeningGenerico? amlScreeningService = null,
    IJudgeService? judgeService = null,
    OpzioniOrchestratore? opzioni = null)
{
    private readonly OpzioniOrchestratore _opzioni = opzioni ?? new OpzioniOrchestratore();

    /// <summary>
    /// Esegue l'istruttoria dall'inizio alla fine, in ordine deterministico. Il chiamante consuma lo
    /// stream per l'avanzamento (<see cref="EventoIstruttoria"/>); l'ultimo evento è sempre
    /// <see cref="IstruttoriaConclusa"/> con lo stato e l'esito finali — anche se ottenerli richiede
    /// solo l'ultimo elemento, un consumatore che vuole solo il risultato può scartare gli altri.
    /// </summary>
    public async IAsyncEnumerable<EventoIstruttoria> EseguiAsync(
        DefinizioneFascicolo definizione,
        string praticaId,
        string tenantId,
        string variante,
        DateOnly dataIstruttoria,
        IReadOnlyList<IngressoDocumento> documenti,
        PolicyClienteRisolta? policyCliente,
        IReadOnlyDictionary<string, ICalcoloDominio> calcolatori,
        string? amlClienteId,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        // ---- Ingresso: classificazione (solo dove il chiamante non ha già risolto l'id) ----
        yield return new NodoAvviato(CapacitaValori.Ingresso);
        var (documentiRisolti, ingressoErrore) = await ClassificaTuttiAsync(documenti, definizione, ct);
        if (ingressoErrore is not null)
        {
            yield return new ErroreTecnico(CapacitaValori.Ingresso, ingressoErrore);
            yield return new NodoConcluso(CapacitaValori.Ingresso, "block", ingressoErrore);
        }
        else
        {
            yield return new NodoConcluso(CapacitaValori.Ingresso, "pass", null);
        }

        // ---- Estrazione: parallela, retry/backoff/timeout per documento ----
        yield return new NodoAvviato(CapacitaValori.Estrazione);
        var (documentiGenerici, illeggibile, illeggibileDettaglio, estrazioneErrore) =
            await EstraiTuttiAsync(documentiRisolti, ct);
        if (estrazioneErrore is not null)
            yield return new ErroreTecnico(CapacitaValori.Estrazione, estrazioneErrore);
        yield return new NodoConcluso(CapacitaValori.Estrazione, illeggibile ? "block" : "pass", illeggibileDettaglio);

        var pratica = new PraticaGenerica(praticaId, tenantId, definizione.Id, variante, documentiGenerici, dataIstruttoria);

        // ---- Validatori (formato campo — già valutati dentro l'estrazione, F2.2) ----
        yield return new NodoAvviato(CapacitaValori.Validatori);
        var (formatoNonValido, formatoNonValidoDettaglio) = TrovaFormatoNonValido(documentiGenerici);
        yield return new NodoConcluso(CapacitaValori.Validatori, formatoNonValido ? "block" : "pass", formatoNonValidoDettaglio);

        // ---- Completezza ----
        yield return new NodoAvviato(CapacitaValori.CalcoliCompletezza);
        var esitoCompletezza = new PassoCompletezza().Esegui(pratica, definizione);

        // ---- Confronti (cross-documento, disaccordi, campi obbligatori) ----
        yield return new NodoAvviato(CapacitaValori.Confronti);
        PassoConfronti.Risultato? esitoConfronti = null;
        string? confrontiErrore = null;
        try
        {
            esitoConfronti = new PassoConfronti().Esegui(pratica, definizione, policyCliente);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            confrontiErrore = ex.Message;
        }
        if (confrontiErrore is not null)
            yield return new ErroreTecnico(CapacitaValori.Confronti, confrontiErrore);
        var risultatoConfronti = esitoConfronti is null ? RisultatoConfrontiVuoto : TraduciConfronti(esitoConfronti);
        var (confrontoBloccante, cause, evidenzaBlocco, segConfronti, infConfronti, segObbligatori, infObbligatori) = risultatoConfronti;
        yield return new NodoConcluso(CapacitaValori.Confronti, confrontoBloccante ? "block" : "pass", confrontiErrore);

        // ---- AML (solo se attivo per la definizione) ----
        // ADR-15 (F3.9): "capacità omessa non emette eventi" resta vero SOLO quando la definizione non
        // dichiara aml.attivo. Quando lo dichiara ma questo deployment non ha un provider configurato
        // (amlScreeningService/amlClienteId nulli), il nodo non sparisce più in silenzio — emette un
        // NodoConcluso esplicito "non_eseguito" + una voce in Informazioni, mai il nulla indistinguibile
        // da "capacità non richiesta".
        bool? amlMatch = null; string? amlLivello = null; string? amlMotivo = null; string? amlErrore = null;
        List<EvidenzaEsito> infoAml = [];
        if (definizione.Aml.Attivo)
        {
            if (amlScreeningService is null || amlClienteId is null)
            {
                const string motivoNonEseguito = "Nessun provider di screening AML/PEP configurato in questo ambiente.";
                yield return new NodoAvviato(CapacitaValori.Aml);
                yield return new NodoConcluso(CapacitaValori.Aml, "non_eseguito", motivoNonEseguito);
                infoAml = [new EvidenzaEsito("Aml", motivoNonEseguito)];
            }
            else
            {
                yield return new NodoAvviato(CapacitaValori.Aml);
                try
                {
                    var esitoAml = await EseguiConRetryAsync(_ => new PassoAml(amlScreeningService).EseguiAsync(amlClienteId, pratica, definizione, ct), ct);
                    amlMatch = esitoAml.Match; amlLivello = esitoAml.Livello; amlMotivo = esitoAml.MotivoMatch;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    amlErrore = ex.Message;
                }
                if (amlErrore is not null)
                    yield return new ErroreTecnico(CapacitaValori.Aml, amlErrore);
                else
                    yield return new NodoConcluso(CapacitaValori.Aml, amlMatch == true ? "block" : "pass", amlMotivo);
            }
        }

        // ---- Giudice di coerenza (solo se attivo) — un rilievo non decide mai l'esito (D1.3) ----
        List<EvidenzaEsito> segGiudice = [], infGiudice = [];
        string? giudiceErrore = null;
        if (definizione.Giudice.Attivo && judgeService is not null)
        {
            yield return new NodoAvviato(CapacitaValori.Giudice);
            PassoCoerenza.Risultato? esitoGiudice = null;
            try
            {
                esitoGiudice = await EseguiConRetryAsync(_ => new PassoCoerenza(judgeService).EseguiAsync(tenantId, pratica, definizione, ct), ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                giudiceErrore = ex.Message;
            }

            if (giudiceErrore is not null)
            {
                yield return new ErroreTecnico(CapacitaValori.Giudice, giudiceErrore);
            }
            else
            {
                var canale = InstradamentoEsito.Instrada(definizione.Giudice.Gravita, statoForte: true);
                if (!esitoGiudice!.Coerente)
                {
                    var evidenze = esitoGiudice.Incongruenze.Select(i => new EvidenzaEsito("Giudice", i)).ToList();
                    if (canale == CanaleEsito.Segnala) segGiudice = evidenze;
                    else if (canale == CanaleEsito.Informa) infGiudice = evidenze;
                }
                yield return new NodoConcluso(CapacitaValori.Giudice, "pass", null); // D1.3: il giudice non blocca mai la pipeline
            }
        }

        // ---- Calcoli (tutti quelli dichiarati) ----
        yield return new NodoAvviato(CapacitaValori.CalcoliCompletezza);
        string? calcoloMotivo = null;
        IReadOnlyDictionary<string, decimal>? calcoloUscite = null;
        string? calcoloErrore = null;
        foreach (var calcolo in definizione.Calcoli)
        {
            try
            {
                var risultato = new PassoCalcoli().Esegui(calcolo.Id, pratica, definizione, calcolatori);
                calcoloUscite = risultato.Calcolo.Uscite;
                calcoloMotivo ??= risultato.Calcolo.Motivo;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                calcoloErrore = ex.Message;
            }
        }
        if (calcoloErrore is not null)
            yield return new ErroreTecnico(CapacitaValori.CalcoliCompletezza, calcoloErrore);
        var calcoliIncompleti = esitoCompletezza.Completa == false;
        yield return new NodoConcluso(CapacitaValori.CalcoliCompletezza,
            calcoliIncompleti || calcoloMotivo is not null ? "block" : "pass",
            calcoliIncompleti ? $"documenti mancanti: {string.Join(", ", esitoCompletezza.Mancanti)}" : calcoloMotivo);

        // ---- Nodi tecnicamente falliti: mai un esito silenzioso ----
        var nodiNonRisolti = new List<string>();
        if (ingressoErrore is not null) nodiNonRisolti.Add(definizione.Pipeline.FirstOrDefault(p => p.Capacita == CapacitaValori.Ingresso)?.Nome ?? CapacitaValori.Ingresso);
        if (estrazioneErrore is not null) nodiNonRisolti.Add(definizione.Pipeline.FirstOrDefault(p => p.Capacita == CapacitaValori.Estrazione)?.Nome ?? CapacitaValori.Estrazione);
        if (confrontiErrore is not null) nodiNonRisolti.Add(definizione.Pipeline.FirstOrDefault(p => p.Capacita == CapacitaValori.Confronti)?.Nome ?? CapacitaValori.Confronti);
        if (amlErrore is not null) nodiNonRisolti.Add(definizione.Pipeline.FirstOrDefault(p => p.Capacita == CapacitaValori.Aml)?.Nome ?? CapacitaValori.Aml);
        if (giudiceErrore is not null) nodiNonRisolti.Add(definizione.Pipeline.FirstOrDefault(p => p.Capacita == CapacitaValori.Giudice)?.Nome ?? CapacitaValori.Giudice);
        if (calcoloErrore is not null) nodiNonRisolti.Add(definizione.Pipeline.FirstOrDefault(p => p.Capacita == CapacitaValori.CalcoliCompletezza)?.Nome ?? CapacitaValori.CalcoliCompletezza);

        yield return new NodoConcluso(CapacitaValori.Decisione, "pass", null);

        var stato = new StatoIstruttoria(
            Illeggibile: illeggibile, IlleggibileDettaglio: illeggibileDettaglio,
            FormatoNonValido: formatoNonValido, FormatoNonValidoDettaglio: formatoNonValidoDettaglio,
            ConfrontoBloccante: confrontoBloccante, CauseBloccanti: cause, ConfrontoEvidenza: evidenzaBlocco,
            NodiNonRisolti: nodiNonRisolti,
            AmlMatch: amlMatch, AmlLivello: amlLivello, AmlMotivo: amlMotivo,
            Completa: esitoCompletezza.Completa, Mancanti: esitoCompletezza.Mancanti,
            CalcoloMotivo: calcoloMotivo, CalcoloUscite: calcoloUscite,
            FascicoloGenerato: true, TestoFinaleAgente: null,
            FonteUnica: esitoConfronti?.CampoCriticoSenzaCorroborazione ?? false,
            CampiFonteUnica: esitoConfronti?.CampiFonteUnica ?? [],
            SegnalazioniGiudice: segGiudice, InformazioniGiudice: infGiudice,
            SegnalazioniConfronti: segConfronti, InformazioniConfronti: infConfronti,
            SegnalazioniValidatori: TrovaSegnalazioniValidatori(documentiGenerici), InformazioniValidatori: TrovaInformazioniValidatori(documentiGenerici),
            DisaccordiInformativi: esitoConfronti is null ? [] : esitoConfronti.DisaccordiInformativi.Select(d => new EvidenzaEsito(d.Campo, DescriviDisaccordo(d))).ToList(),
            SegnalazioniCampiObbligatori: segObbligatori, InformazioniCampiObbligatori: infObbligatori,
            InformazioniAml: infoAml);

        var esito = Esito.DerivatoreEsito.Deriva(stato);
        yield return new IstruttoriaConclusa(stato, esito);
    }

    // ---- Ingresso ----

    private async Task<(IReadOnlyList<(string DocumentoId, IngressoDocumento Ingresso)> Documenti, string? Errore)> ClassificaTuttiAsync(
        IReadOnlyList<IngressoDocumento> documenti, DefinizioneFascicolo definizione, CancellationToken ct)
    {
        var risolti = new List<(string, IngressoDocumento)>();
        foreach (var doc in documenti)
        {
            if (doc.DocumentoId is { Length: > 0 } id)
            {
                if (definizione.Documenti.Any(d => d.Id == id))
                    risolti.Add((id, doc));
                continue; // id sconosciuto: escluso, mai un'eccezione (stesso principio del classificatore)
            }

            if (classificatore is null)
                continue;

            try
            {
                await using var contenuto = doc.ApriContenuto();
                var esito = await EseguiConRetryAsync(_ => classificatore.ClassificaAsync(contenuto, doc.NomeFile, ct), ct);
                if (esito.TipoDocumentoId is { Length: > 0 } tipo)
                    risolti.Add((tipo, doc));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return (risolti, ex.Message);
            }
        }
        return (risolti, null);
    }

    // ---- Estrazione ----

    private async Task<(IReadOnlyList<DocumentoGenerico> Documenti, bool Illeggibile, string? Dettaglio, string? Errore)> EstraiTuttiAsync(
        IReadOnlyList<(string DocumentoId, IngressoDocumento Ingresso)> documenti, CancellationToken ct)
    {
        using var semaforo = new SemaphoreSlim(Math.Max(1, _opzioni.ConcorrenzaEstrazione));
        string? illeggibileDettaglio = null;
        string? errore = null;
        var risultati = new DocumentoGenerico?[documenti.Count];

        var compiti = documenti.Select(async (voce, indice) =>
        {
            await semaforo.WaitAsync(ct);
            try
            {
                await using var contenuto = voce.Ingresso.ApriContenuto();
                var campi = await EseguiConRetryAsync(_ => new PassoEstrazione(estrattore).EseguiAsync(contenuto, voce.DocumentoId, voce.Ingresso.NomeFile, ct), ct);
                risultati[indice] = new DocumentoGenerico(voce.DocumentoId, voce.DocumentoId, voce.Ingresso.NomeFile, EstensioneDi(voce.Ingresso.NomeFile), campi);
            }
            catch (DocumentoIstruttoriaIlleggibileException ex)
            {
                // Domain-level, non tecnico: mai un retry (rileggere lo stesso documento non lo rende
                // leggibile), e non impedisce agli ALTRI documenti di estrarre — "cause tutte".
                illeggibileDettaglio ??= ex.Message;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                errore ??= $"{voce.DocumentoId}: {ex.Message}";
            }
            finally
            {
                semaforo.Release();
            }
        });

        await Task.WhenAll(compiti);
        return (risultati.Where(d => d is not null).Select(d => d!).ToList(), illeggibileDettaglio is not null, illeggibileDettaglio, errore);
    }

    private static string EstensioneDi(string nomeFile) => Path.GetExtension(nomeFile).TrimStart('.').ToLowerInvariant();

    // ---- Validatori ----

    private static (bool FormatoNonValido, string? Dettaglio) TrovaFormatoNonValido(IReadOnlyList<DocumentoGenerico> documenti)
    {
        var campo = documenti.SelectMany(d => d.Campi).FirstOrDefault(c => c.Stato == StatoCampo.FormatoNonValido);
        return campo is null ? (false, null) : (true, $"{campo.Nome}: {campo.Nota}");
    }

    private static IReadOnlyList<EvidenzaEsito> TrovaSegnalazioniValidatori(IReadOnlyList<DocumentoGenerico> documenti) =>
        documenti.SelectMany(d => d.Campi).Where(c => c.Stato == StatoCampo.DaVerificare)
            .Select(c => new EvidenzaEsito(c.Nome, c.Nota ?? "da verificare")).ToList();

    private static IReadOnlyList<EvidenzaEsito> TrovaInformazioniValidatori(IReadOnlyList<DocumentoGenerico> documenti) =>
        documenti.SelectMany(d => d.Campi).Where(c => c.Stato == StatoCampo.Presente && c.GravitaValidatore == GravitaValori.Informativa)
            .Select(c => new EvidenzaEsito(c.Nome, c.Nota ?? "nota")).ToList();

    // ---- Confronti → StatoIstruttoria (F2.3 → F2.4, mai istradata due volte) ----

    /// <summary>
    /// Stessa traduzione di <c>LiveTranslatorGenerico.SuValutaConfrontiCompletato</c> (App.IstruttoriaDemoWeb)
    /// e di <c>DerivatoreEsitoParitaTests</c> (repository prodotto, F2.4) — promossa qui, il punto unico
    /// annunciato nel `CLAUDE.md` di F2.4: <c>PassoConfronti.Risultato</c> → i campi di
    /// <see cref="StatoIstruttoria"/> su confronti/disaccordi/campi obbligatori, via
    /// <see cref="InstradamentoEsito"/>.
    /// </summary>
    private static readonly (bool Bloccante, List<CausaBloccante> Cause, List<EvidenzaEsito> Evidenza,
            List<EvidenzaEsito> SegnalazioniConfronti, List<EvidenzaEsito> InformazioniConfronti,
            List<EvidenzaEsito> SegnalazioniCampiObbligatori, List<EvidenzaEsito> InformazioniCampiObbligatori)
        RisultatoConfrontiVuoto = (false, [], [], [], [], [], []);

    private static (bool Bloccante, List<CausaBloccante> Cause, List<EvidenzaEsito> Evidenza,
            List<EvidenzaEsito> SegnalazioniConfronti, List<EvidenzaEsito> InformazioniConfronti,
            List<EvidenzaEsito> SegnalazioniCampiObbligatori, List<EvidenzaEsito> InformazioniCampiObbligatori)
        TraduciConfronti(PassoConfronti.Risultato r)
    {
        var bloccante = false;
        var cause = new List<CausaBloccante>();
        var evidenza = new List<EvidenzaEsito>();
        var segnalazioniConfronti = new List<EvidenzaEsito>();
        var informazioniConfronti = new List<EvidenzaEsito>();
        var segnalazioniCampiObbligatori = new List<EvidenzaEsito>();
        var informazioniCampiObbligatori = new List<EvidenzaEsito>();

        foreach (var e in r.Esiti)
        {
            if (e.Esito == "ok")
                continue;
            if (e.Esito == "indeterminato")
            {
                var ev = new EvidenzaEsito($"Non valutabile: {e.Nome}", e.Dettaglio ?? "Non è possibile determinare se questa regola si applica.");
                switch (InstradamentoEsito.Instrada(e.Gravita, statoForte: false))
                {
                    case CanaleEsito.Segnala: segnalazioniConfronti.Add(ev); break;
                    case CanaleEsito.Informa: informazioniConfronti.Add(ev); break;
                }
                continue;
            }

            var evidenzaV = new EvidenzaEsito(e.Nome, e.Dettaglio ?? "violato");
            switch (InstradamentoEsito.Instrada(e.Gravita, statoForte: true))
            {
                case CanaleEsito.Blocca:
                    bloccante = true;
                    evidenza.Add(evidenzaV);
                    cause.Add(new CausaBloccante(e.Nome, e.Dettaglio ?? "violato", e.Famiglia));
                    break;
                case CanaleEsito.Segnala: segnalazioniConfronti.Add(evidenzaV); break;
                case CanaleEsito.Informa: informazioniConfronti.Add(evidenzaV); break;
            }
        }

        foreach (var d in r.DisaccordiBloccanti)
        {
            bloccante = true;
            evidenza.Add(new EvidenzaEsito(d.Campo, DescriviDisaccordo(d)));
            cause.Add(new CausaBloccante(d.Campo, DescriviDisaccordo(d), FamigliaConfrontoValori.Disaccordo));
        }

        foreach (var m in r.CampiObbligatoriMancanti)
        {
            var dettaglio = $"Campo obbligatorio '{m.Campo}' non presente nel documento '{m.DocumentoId}'.";
            var ev = new EvidenzaEsito(m.Campo, dettaglio);
            switch (InstradamentoEsito.Instrada(m.Gravita, statoForte: true))
            {
                case CanaleEsito.Blocca:
                    bloccante = true;
                    evidenza.Add(ev);
                    cause.Add(new CausaBloccante(m.Campo, dettaglio, FamigliaConfrontoValori.CampoMancante));
                    break;
                case CanaleEsito.Segnala: segnalazioniCampiObbligatori.Add(ev); break;
                case CanaleEsito.Informa: informazioniCampiObbligatori.Add(ev); break;
            }
        }

        return (bloccante, cause, evidenza, segnalazioniConfronti, informazioniConfronti, segnalazioniCampiObbligatori, informazioniCampiObbligatori);
    }

    private static string DescriviDisaccordo(ConsolidamentoPratica.DisaccordoCampo d) =>
        $"Campo '{d.Campo}' non è uguale su tutti i documenti: " + string.Join(", ", d.Valori.Select(v => $"{v.DocumentoId}='{v.Valore}'")) + ".";

    // ---- Retry con backoff esponenziale — solo su errori transitori (429/5xx), timeout per chiamata ----

    private async Task<T> EseguiConRetryAsync<T>(Func<CancellationToken, Task<T>> azione, CancellationToken ct)
    {
        var attesa = _opzioni.BackoffEffettivo;
        for (var tentativo = 1; ; tentativo++)
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(_opzioni.TimeoutEffettivo);
            try
            {
                return await azione(timeoutCts.Token);
            }
            catch (AiHttpException ex) when (tentativo < _opzioni.TentativiMassimi && (ex.Status == 429 || ex.Status is >= 500 and < 600))
            {
                await Task.Delay(attesa, ct);
                attesa *= 2;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested && tentativo < _opzioni.TentativiMassimi)
            {
                // Timeout della singola chiamata (non una cancellazione del chiamante): stesso trattamento di un errore transitorio.
                await Task.Delay(attesa, ct);
                attesa *= 2;
            }
        }
    }
}
