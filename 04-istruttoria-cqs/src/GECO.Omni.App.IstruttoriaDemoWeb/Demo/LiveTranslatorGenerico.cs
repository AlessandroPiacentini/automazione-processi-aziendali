using System.Globalization;
using System.Text.Json;
using GECO.Omni.Abstractions;
using GECO.Omni.Istruttoria;
using GECO.Omni.Istruttoria.Tools;
using GECO.Omni.Tools.Hil;

namespace GECO.Omni.App.IstruttoriaDemoWeb.Demo;

/// <summary>
/// Traduce lo stream reale di <see cref="AgentEvent"/> dell'orchestratore (più il JSON dei 7 tool
/// generici — i 5 della spec Fase 4 più <c>screening_aml</c>/<c>valuta_coerenza</c>, P3
/// `docs/plans/istruttoria-generica-chiusura-limiti.md`) sui nodi della pipeline della definizione
/// attiva — equivalente generico di <c>LiveTranslator</c> (App.CqsDemoWeb), **re-indicizzato per
/// capacità** (spec §4.4) invece che per indice numerico: ogni nodo di <c>pipeline[]</c> dichiara una
/// <c>capacita</c>, e questo traduttore mappa capacità → id di nodo. Se la definizione attiva omette
/// un nodo per una capacità (es. <c>aml</c> quando <c>aml.attivo: false</c>), quella capacità
/// semplicemente non emette eventi: nessun buco, nessun indice sfalsato (spec §4.4 riga 384).
///
/// Stateful per singola run (un'istanza per pratica), stessa logica di macchina a stati del cablato:
/// <c>ingresso</c>/<c>estrazione</c>/<c>validatori</c>/<c>confronti</c> si risolvono insieme al primo
/// tool successivo all'estrazione (le sotto-fasi della stessa lettura documentale);
/// <c>calcoli-completezza</c> aspetta sia <c>verifica_completezza</c> sia <c>esegui_calcolo</c>.
/// </summary>
internal sealed class LiveTranslatorGenerico(PraticaGenerica pratica, DefinizioneFascicolo definizione)
{
    private readonly IReadOnlyDictionary<string, string> _nodoPerCapacita =
        definizione.Pipeline.ToDictionary(p => p.Capacita, p => p.Id);

    private bool _extractionStarted;
    private bool _estrazioneFinalizzata;
    private bool _pipelineBloccata;

    // Correzione "controllo non concluso" (1 settembre 2026, ORDINE-LAVORO-PRODOTTO-CQS.md): l'ipotesi
    // iniziale ("il run non attende il giudice, ancora in volo alla sospensione") era sbagliata nel
    // meccanismo — verificato coi log (Debug, AgentOrchestrator): `AgentOrchestrator.RunLoopAsync` già
    // attende l'INTERO batch di un turno con `Task.WhenAll` prima di produrre un solo `ToolCallCompleted`
    // (corretto il 31 agosto, "la race del dispatch parallelo") — quando l'LLM chiama
    // valuta_confronti+screening_aml+valuta_coerenza+... nello STESSO turno (osservato dal vivo: "Turn 2:
    // dispatching 5 tool call(s)"), il giudice ha GIÀ finito quando l'esito viene finalizzato. Il vero
    // difetto è qui: gli eventi ToolCallCompleted di quel turno arrivano nell'ordine dell'array tool_calls
    // (deciso dal modello), non nell'ordine di completamento reale — se valuta_confronti (bloccante) viene
    // processato PRIMA di valuta_coerenza nello stesso batch, `_pipelineBloccata` diventa vero a metà
    // iterazione e il `Su*Completato` del giudice (già arrivato, già calcolato) si ferma sulla guardia
    // `if (_pipelineBloccata) return;` — scartando un risultato vero invece di uno ancora mancante.
    // Verificato: quando il modello chiama valuta_confronti DA SOLO in un turno separato (dopo aver visto
    // un turno precedente bloccare), il giudice non viene mai nemmeno dispacciato — quel caso resta
    // pulito per costruzione (SuDispatch esce subito se `_pipelineBloccata`, corretto, invariato).
    // Fix: distinguere "bloccato in un turno PRECEDENTE" (dispatch nuovo dopo un blocco già noto — va
    // ignorato, comportamento voluto) da "bloccato in QUESTO STESSO turno" (un fratello di batch il cui
    // risultato è già arrivato — va elaborato per intero, "esito uno, cause tutte" richiede che TUTTI i
    // nodi del batch abbiano la possibilità di essere aggregati, non solo il primo in ordine di array).
    private int _turnCorrente;
    private int? _turnBloccoInsorto;
    private readonly HashSet<string> _calcoliAttesi = [];
    private readonly HashSet<string> _calcoliCompletati = [];
    private bool _calcoliEmesso;

    // Diagnosi P1: un nodo "work" che non arriva mai a "pass"/
    // "block" (giudice AI mai risolto, calcoli mai nemmeno dispatchati) non deve mai lasciare che
    // EmettiEsito scivoli silenziosamente a "Fonte unica" o al verde — va nominato esplicitamente.
    private readonly HashSet<string> _capacitaTerminali = [];
    // Tappa 1.2c: quali capacità sono state DAVVERO dispatchate (mai
    // rimosso, solo aggiunto — popolato da EmettiStage su status "work"). Distingue "mai avviata perché
    // la pipeline si era già bloccata altrove" (comportamento atteso, non va segnalato) da "avviata e
    // mai conclusa" (il difetto vero — vedi EmettiEsito).
    private readonly HashSet<string> _capacitaAvviate = [];
    private IReadOnlyList<string> _nodiNonRisolti = [];

    private bool _illeggibile;
    private string? _illeggibileDettaglio;

    private bool _formatoNonValido;
    private string? _formatoNonValidoDettaglio;

    /// <summary>Una violazione bloccante trovata — Punto 3: tiene traccia di TUTTE le cause, non solo la prima, e della loro famiglia (quale storia raccontare a un revisore).</summary>
    private sealed record CausaBloccante(string Nome, string Dettaglio, string Famiglia);

    private bool _confrontoBloccante;
    private readonly List<CausaBloccante> _causeBloccanti = [];
    private readonly List<EvidenceUi> _confrontoEvidenza = [];

    // Punto 3: un confronto violato NON bloccante
    // (gravità attenzione/informativa — es. le nuove regole *-in-scadenza) non era mai smistato: finiva
    // nella stessa _confrontoEvidenza piatta di uno bloccante, indistinguibile al suo interno. Il
    // giudice ha già Segnalazioni/Informazioni separate (D1.3, _segnalazioniGiudice/_informazioniGiudice
    // sotto); i confronti cross-documento no — stessa forma del problema, stesso trattamento ora.
    private readonly List<EvidenceUi> _segnalazioniConfronti = [];
    private readonly List<EvidenceUi> _informazioniConfronti = [];

    // Punto Policy Cliente, validatori[].gravita (31 agosto 2026): un validatore fallito con gravità
    // attenzione/informativa non blocca più (solo bloccante lo fa, via _formatoNonValido sotto) — le
    // stesse due liste dedicate già in uso per giudice/confronti, non riusate direttamente (un
    // validatore non è né l'uno né l'altro, merita la propria evidenza nominata).
    private readonly List<EvidenceUi> _segnalazioniValidatori = [];
    private readonly List<EvidenceUi> _informazioniValidatori = [];

    private bool _fonteUnica;
    private IReadOnlyList<string> _campiFonteUnica = [];

    // Punto 0: disaccordi su campi multi-documento non
    // coperti da un confronti[] dichiarato. Su campo critico si comportano come un confronto violato
    // bloccante (_confrontoBloccante/_confrontoEvidenza, sopra — stesso meccanismo, non uno nuovo); su
    // campo non critico restano solo un'informazione, mai un esito.
    private readonly List<EvidenceUi> _disaccordiInformativi = [];

    // Punto 1, passo B: campi[].obbligatorio mai
    // arrivati popolati per un documento presente. 'Blocca' confluisce nella stessa
    // _confrontoBloccante/_confrontoEvidenza di sopra (stesso trattamento di un confronto violato
    // bloccante); 'Segnala'/'Informa' hanno una lista propria (un campo obbligatorio mancante non è né
    // un confronto né un validatore, merita la propria evidenza nominata, come i validatori sopra).
    private readonly List<EvidenceUi> _segnalazioniCampiObbligatori = [];
    private readonly List<EvidenceUi> _informazioniCampiObbligatori = [];

    private bool? _amlMatch;
    private string? _amlLivello;
    private string? _amlMotivo;

    private bool? _coerente;
    private IReadOnlyList<string> _motivazioniCoerenza = [];
    private IReadOnlyList<string> _incongruenzeCoerenza = [];

    // D1.3: il giudice AI non decide più l'esito — solo
    // segnala (gravità 'attenzione') o informa (gravità 'informativa'), secondo definizione.Giudice.Gravita.
    // Popolate solo da SuValutaCoerenzaCompletato, mai da nessun altro percorso di blocco.
    private readonly List<EvidenceUi> _segnalazioniGiudice = [];
    private readonly List<EvidenceUi> _informazioniGiudice = [];

    private bool? _completa;
    private IReadOnlyList<string> _mancanti = [];

    // Blocco 1 (ordine-lavoro-demo-vendibile.md, 2 settembre 2026): la checklist intera (richiesti,
    // presenti, inattesi), non solo i mancanti — popolata da SuVerificaCompletezzaCompletato, che emette
    // anche l'evento 'checklist' dedicato per il pannello. _statiScadenzaPerDocumento è popolato PRIMA,
    // da SuValutaConfrontiCompletato (le scadenze arrivano dal nodo 'confronti', mai ricalcolate qui —
    // "riusa quegli esiti", non li duplica): documento → (stato "scaduto"/"in-scadenza", dettaglio che lo
    // motiva, già prodotto da ConfrontoEngine con i valori reali).
    private IReadOnlyList<string> _richiestiCompletezza = [];
    private IReadOnlyList<string> _presentiCompletezza = [];
    private IReadOnlyList<string> _inattesiCompletezza = [];
    private readonly Dictionary<string, (string Stato, string Dettaglio)> _statiScadenzaPerDocumento = new();

    // Blocco 3 (ordine-lavoro-demo-vendibile.md, 2 settembre 2026): esito grezzo ("ok"/"violato"/
    // "indeterminato" + dettaglio) di OGNI confronto valutato in questa esecuzione, per id — alimenta
    // EmettiRequisitiAssicurativi (e qualunque futuro pannello di gruppo), mai ricalcolato altrove.
    private readonly Dictionary<string, (string Stato, string? Dettaglio)> _esitiConfrontiById = new();

    private IReadOnlyDictionary<string, decimal>? _calcoloUscite;
    private string? _calcoloMotivo;

    private bool _fascicoloGenerato;
    private string? _testoFinaleAgente;

    /// <summary>Il documento servito come foto (resa <c>.foto.</c>), se il fascicolo ne ha uno — unico punto pensato per il gate qualità.</summary>
    private readonly DocumentoGenerico? _docFoto =
        pratica.Documenti.FirstOrDefault(d => d.NomeFile.Contains(".foto.", StringComparison.OrdinalIgnoreCase));

    /// <summary>Traduce un evento senza mai chiudere lo stream su una sospensione "soft" — stesso principio del cablato, vedi <see cref="EDecisivo"/>.</summary>
    public List<(string Type, string Data)> Traduci(AgentEvent evt)
    {
        var uscita = new List<(string, string)>();

        switch (evt)
        {
            case TurnStarted iniziato:
                _turnCorrente = iniziato.TurnNumber;
                break;
            case ToolCallDispatched dispatched:
                SuDispatch(dispatched, uscita);
                break;
            case ToolCallCompleted completed:
                SuCompletato(completed, uscita);
                break;
            case RunSuspended sospeso:
                _testoFinaleAgente ??= sospeso.Reason;
                break;
            case RunCompleted completato:
                _testoFinaleAgente ??= completato.FinalResult.FinalText;
                break;
            case RunError errore:
                uscita.Add(("notice", SseJson.Write(new ErrorEvent(FriendlyErrors.DaMessaggio(errore.Message)))));
                break;
        }

        return uscita;
    }

    /// <summary>
    /// True se la pratica ha raggiunto un checkpoint narrativo reale — il chiamante deve fermarsi qui,
    /// non riprendere oltre. D1.3: un rilievo del giudice
    /// (<c>_coerente == false</c>) non è più decisivo — è una segnalazione/informazione, la pipeline deve
    /// proseguire fino ai controlli deterministici, mai fermarsi solo perché il giudice ha un'opinione.
    /// </summary>
    public bool EDecisivo() =>
        _illeggibile || _formatoNonValido || _confrontoBloccante || _amlMatch == true ||
        _completa == false || _calcoloMotivo is not null || _fascicoloGenerato;

    /// <summary>Sintesi finale — va chiamato esattamente una volta, quando il chiamante ha deciso di fermarsi per davvero.</summary>
    public List<(string Type, string Data)> EmettiEsitoFinale()
    {
        var uscita = new List<(string, string)>();
        EmettiEsito(uscita);
        return uscita;
    }

    private void EmettiStage(List<(string, string)> uscita, string capacita, string status, string? dettaglio)
    {
        if (status == "work")
            _capacitaAvviate.Add(capacita);
        if (status is "pass" or "block")
            _capacitaTerminali.Add(capacita);
        if (_nodoPerCapacita.TryGetValue(capacita, out var nodoId))
            uscita.Add(("stage", SseJson.Write(new StageEvent(nodoId, status, dettaglio))));
    }

    /// <summary>
    /// I nodi che la definizione attiva dichiara davvero attivi (aml/giudice solo se
    /// <c>aml.attivo</c>/<c>giudice.attivo</c>, gli altri sempre) ma che non hanno mai raggiunto uno
    /// stato terminale (<c>pass</c>/<c>block</c>) — diagnosi P1:
    /// copre sia il tool dispatchato-ma-mai-risolto (spinner eterno, es. <c>valuta_coerenza</c>) sia il
    /// tool mai dispatchato affatto (nodo grigio, es. <c>verifica_completezza</c>/<c>esegui_calcolo</c>)
    /// — nessuna delle due condizioni deve poter produrre un esito verde o "Fonte unica" come se tutto
    /// fosse andato bene.
    /// </summary>
    private IReadOnlyList<(string Capacita, string Nome)> CapacitaAttiveNonTerminali()
    {
        var attive = new List<string>
        {
            CapacitaValori.Ingresso, CapacitaValori.Estrazione, CapacitaValori.Validatori,
            CapacitaValori.Confronti, CapacitaValori.CalcoliCompletezza,
        };
        if (definizione.Aml.Attivo)
            attive.Add(CapacitaValori.Aml);
        if (definizione.Giudice.Attivo)
            attive.Add(CapacitaValori.Giudice);

        return attive
            .Where(cap => !_capacitaTerminali.Contains(cap) && _nodoPerCapacita.ContainsKey(cap))
            .Select(cap => (cap, definizione.Pipeline.First(p => p.Capacita == cap).Nome))
            .ToList();
    }

    /// <summary>
    /// True se un completamento arrivato ORA va ignorato perché la pipeline si è bloccata in un turno
    /// PRECEDENTE (dispatch nuovo dopo un blocco già noto) — false se il blocco è appena scattato in
    /// QUESTO STESSO turno (un fratello di batch il cui risultato reale va comunque elaborato). Vedi il
    /// commento sopra i campi `_turnCorrente`/`_turnBloccoInsorto`.
    /// </summary>
    private bool DaIgnorarePerBloccoPrecedente() => _pipelineBloccata && _turnBloccoInsorto != _turnCorrente;

    private void SuDispatch(ToolCallDispatched d, List<(string, string)> uscita)
    {
        if (_pipelineBloccata)
            return;

        switch (d.ToolName)
        {
            case EstraiDocumentoTool.Name:
                if (!_extractionStarted)
                {
                    _extractionStarted = true;
                    EmettiStage(uscita, CapacitaValori.Ingresso, "work", "controllo qualità in ingresso");
                    EmettiStage(uscita, CapacitaValori.Estrazione, "work", "estrazione campi in corso");
                }
                break;
            case ValutaConfrontiTool.Name:
                FinalizzaEstrazioneSeNecessario(uscita);
                if (!_pipelineBloccata)
                    EmettiStage(uscita, CapacitaValori.Confronti, "work", "confronto dei dati ripetuti tra i documenti");
                break;
            case ScreeningAmlTool.Name:
                FinalizzaEstrazioneSeNecessario(uscita);
                if (!_pipelineBloccata)
                    EmettiStage(uscita, CapacitaValori.Aml, "work", "screening PEP / liste sanzioni");
                break;
            case ValutaCoerenzaTool.Name:
                FinalizzaEstrazioneSeNecessario(uscita);
                if (!_pipelineBloccata)
                    EmettiStage(uscita, CapacitaValori.Giudice, "work", "il giudice AI valuta la coerenza");
                break;
            case VerificaCompletezzaTool.Name:
            case EseguiCalcoloTool.Name:
                FinalizzaEstrazioneSeNecessario(uscita);
                if (_pipelineBloccata)
                    break;
                _calcoliAttesi.Add(d.ToolName);
                if (_calcoliAttesi.Count == 1)
                    EmettiStage(uscita, CapacitaValori.CalcoliCompletezza, "work", "calcolo di dominio e completezza documentale");
                break;
            case GeneraFascicoloTool.Name:
            case AskUserQuestionTool.Name:
                FinalizzaEstrazioneSeNecessario(uscita);
                FinalizzaCalcoliSeNecessario(uscita);
                break;
        }
    }

    private void SuCompletato(ToolCallCompleted c, List<(string, string)> uscita)
    {
        using var json = ProvaFarParse(c.Result.OutputJson);

        switch (c.ToolName)
        {
            case EstraiDocumentoTool.Name:
                SuEstraiDocumentoCompletato(c, json, uscita);
                break;
            case ValutaConfrontiTool.Name:
                SuValutaConfrontiCompletato(json, uscita);
                break;
            case ScreeningAmlTool.Name:
                SuScreeningAmlCompletato(json, uscita);
                break;
            case ValutaCoerenzaTool.Name:
                SuValutaCoerenzaCompletato(json, uscita);
                break;
            case VerificaCompletezzaTool.Name:
                SuVerificaCompletezzaCompletato(json, uscita);
                _calcoliCompletati.Add(c.ToolName);
                FinalizzaCalcoliSeCompleto(uscita);
                break;
            case EseguiCalcoloTool.Name:
                SuEseguiCalcoloCompletato(json, uscita);
                _calcoliCompletati.Add(c.ToolName);
                FinalizzaCalcoliSeCompleto(uscita);
                break;
            case GeneraFascicoloTool.Name:
                if (json is not null && json.RootElement.TryGetProperty("fascicolo", out _))
                    _fascicoloGenerato = true;
                break;
            case AskUserQuestionTool.Name:
                if (json is not null && json.RootElement.TryGetProperty("question", out var domanda) && domanda.ValueKind == JsonValueKind.String)
                    _testoFinaleAgente ??= domanda.GetString();
                break;
        }
    }

    private void SuEstraiDocumentoCompletato(ToolCallCompleted c, JsonDocument? json, List<(string, string)> uscita)
    {
        if (c.Result.LogEntry.ValidationStatus == ToolCallValidationStatus.Blocked || json is null)
        {
            var messaggio = json?.RootElement.TryGetProperty("error", out var err) == true ? err.GetString() : null;
            messaggio ??= "documento non elaborabile.";

            // F2.2 (22/09): campo tipizzato prodotto da EstraiDocumentoTool (Istruttoria.Tools) quando il
            // fallimento è un DocumentoIstruttoriaIlleggibileException — non più un riconoscimento di
            // "illeggibile"/"vuoto" nel testo del messaggio. Assente (chiamata negata dalla strategia di
            // approvazione, JSON di forma diversa dal nostro ErrorResult, o json del tutto assente): non
            // illeggibile, stesso comportamento di prima per quei casi (il testo non conteneva comunque
            // quelle sottostringhe).
            var illeggibile = json?.RootElement.TryGetProperty("illeggibile", out var illEl) == true && illEl.ValueKind == JsonValueKind.True;
            if (illeggibile)
            {
                _illeggibile = true;
                _illeggibileDettaglio = messaggio;

                if (_docFoto is not null)
                {
                    var documentoDefinito = definizione.Documenti.FirstOrDefault(dd => dd.Id == _docFoto.TipoDocumentoId);
                    uscita.Add(("doc", SseJson.Write(new DocEvent(
                        _docFoto.TipoDocumentoId, (documentoDefinito?.Nome ?? _docFoto.TipoDocumentoId) + " (foto)",
                        [new CampoUi("Qualità immagine", "insufficiente", 0.2, true)],
                        Icona: "camera", Illeggibile: true))));
                }
            }
            return;
        }

        if (!json.RootElement.TryGetProperty("documento_id", out var docIdEl))
            return;
        var documentoId = docIdEl.GetString();
        var documento = pratica.Documenti.FirstOrDefault(d => d.Id == documentoId);
        if (documento is null)
            return;

        var documentoDef = definizione.Documenti.FirstOrDefault(dd => dd.Id == documento.TipoDocumentoId);

        var campiUi = new List<CampoUi>();
        if (json.RootElement.TryGetProperty("campi", out var campiEl) && campiEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var campo in campiEl.EnumerateArray())
            {
                var nome = campo.TryGetProperty("Nome", out var n) ? n.GetString() ?? "" : "";

                // 31 agosto 2026: 'Valore' assente è legittimo (campo non estratto dal documento) — ma
                // 'Valore' PRESENTE con un tipo diverso da stringa (es. un booleano/numero JSON nativo,
                // possibile sui nuovi campi tipo: bool come CoperturaVita/CoperturaImpiego) non deve
                // sparire in silenzio, indistinguibile dal caso legittimo: reso visibile invece di scartato.
                if (!LetturaAttesaJson.ProvaLeggereOpzionale(campo, "Valore", out var valore, out var erroreValore))
                {
                    campiUi.Add(new CampoUi(nome, "(valore non leggibile — tipo inatteso)", 0, true));
                    continue;
                }

                var confidence = campo.TryGetProperty("Confidence", out var cf) ? cf.GetDouble() : 0;
                var nota = campo.TryGetProperty("Nota", out var nt) && nt.ValueKind == JsonValueKind.String ? nt.GetString() : null;

                if (valore is null)
                    continue;

                var prov = LeggiProvenienza(campo, documentoId!);
                campiUi.Add(new CampoUi(nome, valore, confidence, nota is not null, prov));

                // F2.2 (22/09): instradamento su Stato/GravitaValidatore (CampoEstrattoGenerico,
                // Istruttoria.Abstractions), prodotti da TrattamentoValidatoreFormale.PerFallimento
                // (Istruttoria.Core) — non più il prefisso testuale della Nota (che resta testo per
                // l'operatore, mostrata invariata in CampoUi/EvidenceUi sopra). Mai un confronto diretto
                // su GravitaValori.* qui (la decisione è già stata presa dall'estrattore, questo strato
                // la legge, non la rifà).
                var stato = campo.TryGetProperty("Stato", out var stEl) && stEl.ValueKind == JsonValueKind.String ? stEl.GetString() : null;
                var gravitaValidatore = campo.TryGetProperty("GravitaValidatore", out var gvEl) && gvEl.ValueKind == JsonValueKind.String ? gvEl.GetString() : null;

                if (stato == nameof(StatoCampo.FormatoNonValido))
                {
                    _formatoNonValido = true;
                    _formatoNonValidoDettaglio ??= $"{nome}: {nota}";
                }
                else if (stato == nameof(StatoCampo.DaVerificare))
                {
                    _segnalazioniValidatori.Add(new EvidenceUi(nome, nota ?? ""));
                }
                else if (gravitaValidatore is not null && nota is not null)
                {
                    // Stato resta Presente (nessun problema reale), ma un validatore ha comunque
                    // prodotto una nota informativa (gravità "informativa") — stesso canale di prima.
                    _informazioniValidatori.Add(new EvidenceUi(nome, nota));
                }
            }
        }

        var comeFoto = documento == _docFoto;
        uscita.Add(("doc", SseJson.Write(new DocEvent(
            documento.TipoDocumentoId, (documentoDef?.Nome ?? documento.TipoDocumentoId) + (comeFoto ? " (foto)" : ""),
            campiUi, documentoDef?.IconaValida(comeFoto) ?? "doc"))));
    }

    private void SuValutaConfrontiCompletato(JsonDocument? json, List<(string, string)> uscita)
    {
        // Diagnosi verifica indipendente: un nodo a
        // monte già bloccante (formali/illeggibile) non impedisce all'agente di chiamare comunque altri
        // tool nello stesso run — solo il vecchio `if (_pipelineBloccata) return;` DOPO la riga d'audit
        // lasciava filtrare comunque quella riga, facendo apparire in traccia passi successivi a uno
        // "stop" dichiarato. La traccia deve riflettere onestamente che ci si è fermati: se la pipeline
        // era già bloccata in un turno PRECEDENTE, questo completamento non produce più nulla, né stage
        // né audit. Se invece il blocco è appena scattato in QUESTO STESSO turno (fratello di batch, vedi
        // `DaIgnorarePerBloccoPrecedente`), il risultato è comunque reale e va elaborato.
        if (json is null || DaIgnorarePerBloccoPrecedente())
            return;

        // Regola di prodotto (31 agosto 2026): 'campo_critico_senza_corroborazione'/'disaccordo_critico'
        // sono calcolati incondizionatamente da valuta_confronti — la loro assenza significa che questo
        // completamento non è attendibile nel suo insieme, non solo su questi due campi. Letti PRIMA di
        // processare 'esiti': se lo strumento è fallito, non si costruisce uno stato parziale da uno JSON
        // che ha già dimostrato di non rispettare il contratto atteso.
        if (!LetturaAttesaJson.ProvaLeggere(json.RootElement, "campo_critico_senza_corroborazione", out var fonteUnicaLetta, out var erroreFonteUnica))
        {
            uscita.Add(("audit", SseJson.Write(new AuditLineEvent(Ora(), "riscontro tra documenti", $"Errore strumento: {erroreFonteUnica}", false))));
            return;
        }
        if (!LetturaAttesaJson.ProvaLeggere(json.RootElement, "disaccordo_critico", out var disaccordoCritico, out var erroreDisaccordoCritico))
        {
            uscita.Add(("audit", SseJson.Write(new AuditLineEvent(Ora(), "riscontro tra documenti", $"Errore strumento: {erroreDisaccordoCritico}", false))));
            return;
        }

        var violatoBloccante = false;
        if (json.RootElement.TryGetProperty("esiti", out var esitiEl) && esitiEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var esito in esitiEl.EnumerateArray())
            {
                var nome = esito.TryGetProperty("Nome", out var n) ? n.GetString() ?? "" : "";
                var stato = esito.TryGetProperty("Esito", out var e) ? e.GetString() : null;
                var gravita = esito.TryGetProperty("Gravita", out var g) ? g.GetString() : null;
                var dettaglio = esito.TryGetProperty("Dettaglio", out var dd) ? dd.GetString() : null;
                var famiglia = esito.TryGetProperty("Famiglia", out var fam) ? fam.GetString() : null;
                famiglia ??= FamigliaConfrontoValori.Disaccordo;
                var confrontoId = esito.TryGetProperty("ConfrontoId", out var cid) ? cid.GetString() : null;

                // Blocco 3 (ordine-lavoro-demo-vendibile.md, 2 settembre 2026): ogni esito, incluso "ok",
                // va tenuto per i pannelli di gruppo (es. "requisiti assicurativi") — l'unico posto dove
                // si sa quale confronto ha risposto cosa in QUESTA esecuzione. Catturato PRIMA del
                // `continue` sotto: un "ok" scartato qui non sarebbe più recuperabile.
                if (confrontoId is not null)
                    _esitiConfrontiById[confrontoId] = (stato ?? "indeterminato", dettaglio);

                if (stato == "ok")
                    continue;

                // Punto 3 — regola di prodotto: una
                // guardia (quando/applica_per_variante) indeterminata, o un'espressione che non si può
                // valutare per dati mancanti, producono lo stesso esito "indeterminato" di ConfrontoEngine
                // (mai "ok", mai "violato" — prima di questa correzione il filtro sopra li trattava come
                // "ok" e li scartava in silenzio: un confronto obbligatorio spento da una guardia muta,
                // stessa classe di P0/P1/D1.1, terza volta in questa settimana che questo strato collassa
                // una distinzione calcolata a monte).
                //
                // Punto Policy Cliente (31 agosto 2026): l'instradamento gravità+stato→canale viveva qui
                // (e in una forma leggermente diversa per "violato" sotto, e in una terza forma ancora
                // per il giudice più in basso in questo file) — tre copie divergenti dello stesso concetto
                // di prodotto. Unificato in `InstradamentoEsito.Instrada` (Istruttoria.Abstractions/Domain):
                // "indeterminato" è lo stato NON forte (statoForte: false) — bloccante non blocca mai su
                // un presupposto non accertato, informativa non fa mai silenzio su un obbligo di legge.
                if (stato == "indeterminato")
                {
                    var evidenzaIndeterminata = new EvidenceUi($"Non valutabile: {nome}", dettaglio ?? "Non è possibile determinare se questa regola si applica.");
                    switch (InstradamentoEsito.Instrada(gravita ?? "", statoForte: false))
                    {
                        case CanaleEsito.Segnala:
                            _segnalazioniConfronti.Add(evidenzaIndeterminata);
                            break;
                        case CanaleEsito.Informa:
                            _informazioniConfronti.Add(evidenzaIndeterminata);
                            break;
                        case CanaleEsito.Silenzio:
                            break; // informativa + indeterminato: deciso esplicitamente dal prodotto, mai un obbligo di legge
                        case CanaleEsito.Blocca:
                            throw new InvalidOperationException($"Confronto '{nome}': stato indeterminato non può mai produrre Blocca — InstradamentoEsito non dovrebbe restituirlo per statoForte:false.");
                    }
                    continue;
                }

                var evidenza = new EvidenceUi(nome, dettaglio ?? "violato");
                var canale = InstradamentoEsito.Instrada(gravita ?? "", statoForte: true);
                switch (canale)
                {
                    case CanaleEsito.Blocca:
                        violatoBloccante = true;
                        _confrontoEvidenza.Add(evidenza);
                        _causeBloccanti.Add(new CausaBloccante(nome, dettaglio ?? "violato", famiglia));
                        break;
                    case CanaleEsito.Segnala:
                        _segnalazioniConfronti.Add(evidenza);
                        break;
                    case CanaleEsito.Informa:
                        _informazioniConfronti.Add(evidenza);
                        break;
                    case CanaleEsito.Silenzio:
                        break; // mai raggiunto oggi (nessun confronto violato+informativa esercitato dal corpus), il canale resta corretto se un domani accadesse
                }

                // Blocco 1b (ordine-lavoro-demo-vendibile.md, 2 settembre 2026): un confronto violato di
                // famiglia 'scadenza' popola lo stato della riga del documento corrispondente nella
                // checklist (Blocco 1a) — 'scaduto' se il blocco è bloccante (il documento è tecnicamente
                // scaduto, DOMINIO), 'in-scadenza' altrimenti (margine di sicurezza, POLICY). Riusa
                // l'esito già calcolato da ConfrontoEngine (nome/dettaglio con i valori reali), non lo
                // ricalcola. Nessuna correlazione trovata (espressione ambigua, o famiglia scadenza su un
                // confronto senza id risolvibile) — nessuna riga marcata, mai un dato inventato.
                if (famiglia == FamigliaConfrontoValori.Scadenza && confrontoId is not null)
                {
                    var confronto = definizione.Confronti.FirstOrDefault(c => c.Id == confrontoId);
                    var documentoId = confronto is null ? null : CorrelazioneDocumentoConfronto.DocumentoCorrelato(confronto, definizione);
                    if (documentoId is not null)
                    {
                        var statoRiga = canale == CanaleEsito.Blocca ? "scaduto" : "in-scadenza";
                        _statiScadenzaPerDocumento[documentoId] = (statoRiga, dettaglio ?? nome);
                    }
                }
            }
        }

        _fonteUnica = fonteUnicaLetta;
        _campiFonteUnica = LeggiArrayStringhe(json.RootElement, "campi_fonte_unica");

        // Punto 0: un disaccordo su un campo
        // critico non coperto da un confronti[] dichiarato è lo stesso scenario di un confronto violato
        // bloccante — stesso trattamento, evidenza con tutti i valori e i documenti di provenienza, mai
        // "i documenti non concordano" da solo.
        if (json.RootElement.TryGetProperty("disaccordi_bloccanti", out var dbEl) && dbEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var d in dbEl.EnumerateArray())
            {
                var campo = d.TryGetProperty("campo", out var c) ? c.GetString() ?? "" : "";
                var dettaglio = d.TryGetProperty("dettaglio", out var dd) ? dd.GetString() : null;
                _confrontoEvidenza.Add(new EvidenceUi(campo, dettaglio ?? "disaccordo fra i documenti"));
                _causeBloccanti.Add(new CausaBloccante(campo, dettaglio ?? $"Campo '{campo}': disaccordo fra i documenti.", FamigliaConfrontoValori.Disaccordo));
            }
        }
        if (json.RootElement.TryGetProperty("disaccordi_informativi", out var diEl) && diEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var d in diEl.EnumerateArray())
            {
                var campo = d.TryGetProperty("campo", out var c) ? c.GetString() ?? "" : "";
                var dettaglio = d.TryGetProperty("dettaglio", out var dd) ? dd.GetString() : null;
                _disaccordiInformativi.Add(new EvidenceUi(campo, dettaglio ?? "disaccordo fra i documenti"));
            }
        }
        // Punto 1, passo B: campi obbligatori mai
        // arrivati popolati — sempre uno stato "forte" (il campo è dichiarato obbligatorio E il
        // documento che dovrebbe portarlo è davvero presente: nessun presupposto non accertato qui, a
        // differenza dei confronti "indeterminato" sopra).
        if (json.RootElement.TryGetProperty("campi_obbligatori_mancanti", out var comEl) && comEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var m in comEl.EnumerateArray())
            {
                var campo = m.TryGetProperty("campo", out var c) ? c.GetString() ?? "" : "";
                var documento = m.TryGetProperty("documento", out var doc) ? doc.GetString() : null;
                var gravita = m.TryGetProperty("gravita", out var g) ? g.GetString() : null;
                var dettaglio = m.TryGetProperty("dettaglio", out var dd) ? dd.GetString() : null;
                var evidenza = new EvidenceUi(campo, dettaglio ?? $"Campo obbligatorio '{campo}' non presente nel documento '{documento}'.");

                switch (InstradamentoEsito.Instrada(gravita ?? "", statoForte: true))
                {
                    case CanaleEsito.Blocca:
                        violatoBloccante = true;
                        _confrontoEvidenza.Add(evidenza);
                        _causeBloccanti.Add(new CausaBloccante(campo, evidenza.V, FamigliaConfrontoValori.CampoMancante));
                        break;
                    case CanaleEsito.Segnala:
                        _segnalazioniCampiObbligatori.Add(evidenza);
                        break;
                    case CanaleEsito.Informa:
                        _informazioniCampiObbligatori.Add(evidenza);
                        break;
                    case CanaleEsito.Silenzio:
                        break; // mai raggiunto: statoForte:true non produce mai Silenzio (vedi InstradamentoEsito.Instrada)
                }
            }
        }

        violatoBloccante = violatoBloccante || disaccordoCritico;

        // Diagnosi P0: la riga d'audit deve nominare il campo,
        // non limitarsi a dire "Fonte unica" — indistinguibile da un vero disaccordo cross-documento
        // su un campo diverso e mai nominato.
        // Punto 3: la riga d'audit elenca TUTTE le
        // cause bloccanti trovate, non solo la prima — un revisore che vede una causa sola quando ce ne
        // sono due corregge quella, rimanda la pratica, e ne scopre un'altra al giro successivo.
        var esitoAudit = violatoBloccante
            ? $"Violato ({_causeBloccanti.Count}): " + string.Join(" | ", _causeBloccanti.Select(c => $"{c.Nome}: {c.Dettaglio}"))
            : (_fonteUnica ? $"Fonte unica:{string.Join(",", _campiFonteUnica)}" : "OK");
        uscita.Add(("audit", SseJson.Write(new AuditLineEvent(Ora(), "riscontro tra documenti", esitoAudit, !violatoBloccante))));

        if (violatoBloccante)
        {
            _pipelineBloccata = true;
            _turnBloccoInsorto ??= _turnCorrente;
            _confrontoBloccante = true;
            EmettiStage(uscita, CapacitaValori.Confronti, "block",
                _causeBloccanti.Count <= 1 ? _causeBloccanti.FirstOrDefault()?.Dettaglio : $"{_causeBloccanti.Count} cause: " + string.Join(" | ", _causeBloccanti.Select(c => c.Nome)));
        }
        else
        {
            EmettiStage(uscita, CapacitaValori.Confronti, "pass", null);
        }

        EmettiRequisitiAssicurativi(uscita);
    }

    /// <summary>
    /// Blocco 3 (ordine-lavoro-demo-vendibile.md, 2 settembre 2026): raggruppa i confronti che
    /// dichiarano <c>gruppo: "requisiti-assicurativi"</c> in un pannello unico — i controlli esistono
    /// già (art. 54 DPR 180/1950), qui si rende visibile che sono un gruppo, non 5 righe sparse nella
    /// traccia d'audit. Nessun nuovo controllo: solo lettura di ciò che <c>valuta_confronti</c> ha già
    /// prodotto (<see cref="_esitiConfrontiById"/>).
    ///
    /// "Non applicabile" (Bibanca/Mazza, criterio esplicito) è distinto da "superato" qui, non nel
    /// motore: <c>ConfrontoEngine</c> restituisce "ok" sia per un vero superamento sia per una guardia
    /// <c>applica_per_variante</c> che esclude la platea corrente (stesso esito grezzo, per costruzione
    /// — vedi <c>ConfrontoEngine.ValutaGuardia</c>) — le due cose si distinguono solo verificando di
    /// nuovo <see cref="Confronto.ApplicaPerVariante"/> contro <c>pratica.Variante</c>, esattamente come
    /// fa il motore stesso, non un'euristica nuova.
    ///
    /// Il riferimento normativo non è un campo nuovo: è estratto dal testo di <c>Spiegazione</c>, che
    /// per i requisiti di legge inizia sempre con "Art. ... :" (verificato sui 4/5 confronti del
    /// gruppo che citano una norma — il quinto, una nota di policy, non ne ha e correttamente non lo
    /// mostra).
    /// </summary>
    private void EmettiRequisitiAssicurativi(List<(string, string)> uscita)
    {
        var confrontiGruppo = definizione.Confronti.Where(c => c.Gruppo == "requisiti-assicurativi").ToList();
        if (confrontiGruppo.Count == 0)
            return;

        var righe = confrontiGruppo.Select(c =>
        {
            var applicabile = c.ApplicaPerVariante is not { Count: > 0 } mappa
                || (mappa.TryGetValue(pratica.Variante, out var vale) && vale);

            var (stato, dettaglio) = _esitiConfrontiById.TryGetValue(c.Id, out var e) ? e : ("non-concluso", (string?)null);
            var statoRiga = !applicabile ? "non-applicabile"
                : stato switch { "ok" => "superato", "violato" => "violato", "indeterminato" => "non-valutabile", _ => "non-concluso" };

            var riferimento = EstraiRiferimentoNormativo(c.Spiegazione);
            return new RequisitoAssicurativoUi(c.Nome, statoRiga, riferimento, applicabile ? dettaglio : null);
        }).ToList();

        uscita.Add(("requisiti_assicurativi", SseJson.Write(new RequisitiAssicurativiEvent(righe))));
    }

    private static readonly System.Text.RegularExpressions.Regex RiferimentoNormativoRegex = new(@"^(Art\.\s*[^:]+):", System.Text.RegularExpressions.RegexOptions.Compiled);

    private static string? EstraiRiferimentoNormativo(string? spiegazione) =>
        spiegazione is null ? null : RiferimentoNormativoRegex.Match(spiegazione) is { Success: true } m ? m.Groups[1].Value : null;

    private void SuScreeningAmlCompletato(JsonDocument? json, List<(string, string)> uscita)
    {
        if (json is null || DaIgnorarePerBloccoPrecedente())
            return;

        // Regola di prodotto (31 agosto 2026 — "il difetto più grave di tutto il progetto"): 'match' è
        // uno screening antiriciclaggio, obbligo di legge. Prima di questa correzione, l'assenza della
        // proprietà (strumento fallito: eccezione, JSON malformato) era indistinguibile da "nessuna
        // corrispondenza" — uno strumento fallito liberava in silenzio un controllo obbligatorio. Ora
        // l'assenza NON conclude il nodo (mai un EmettiStage "pass"): resta non-terminale, la rete di
        // sicurezza P1 lo segnala onestamente come "controllo non concluso" — un controllo che non ha
        // potuto girare non è un controllo superato.
        if (!LetturaAttesaJson.ProvaLeggere(json.RootElement, "match", out var match, out var erroreMatch))
        {
            uscita.Add(("audit", SseJson.Write(new AuditLineEvent(Ora(), "screening antiriciclaggio", $"Errore strumento: {erroreMatch}", false))));
            return;
        }
        _amlMatch = match;
        _amlLivello = json.RootElement.TryGetProperty("livello", out var l) ? l.GetString() : null;
        _amlMotivo = json.RootElement.TryGetProperty("motivo_match", out var mm) ? mm.GetString() : null;

        var esito = match ? $"Match:{_amlLivello}" : "NessunMatch";
        uscita.Add(("audit", SseJson.Write(new AuditLineEvent(Ora(), "screening antiriciclaggio", esito, !match))));

        if (match)
        {
            _pipelineBloccata = true;
            _turnBloccoInsorto ??= _turnCorrente;
            EmettiStage(uscita, CapacitaValori.Aml, "block", _amlMotivo ?? "corrispondenza con la lista di screening");
        }
        else
        {
            EmettiStage(uscita, CapacitaValori.Aml, "pass", null);
        }
    }

    private void SuValutaCoerenzaCompletato(JsonDocument? json, List<(string, string)> uscita)
    {
        if (json is null || DaIgnorarePerBloccoPrecedente())
            return;

        // Trovato indagando D1.1: quando `valuta_coerenza`
        // fallisce (eccezione nel tool, JSON di errore `{error: ...}` — ToolDispatchResult vero e
        // proprio, non un dispatch mai risolto), la proprietà "coerente" è assente. Leggerla con
        // `TryGetProperty(...) && ...` la trattava come `false` per default — un errore del TOOL
        // diventava indistinguibile da "il giudice ha trovato un'incoerenza". Corretto qui per primo
        // (D1.1), poi generalizzato in `LetturaAttesaJson` (31 agosto 2026) dopo aver trovato lo stesso
        // idioma ripetuto su `match`/`completa`/`campo_critico_senza_corroborazione`/`disaccordo_critico`
        // — un punto unico, non un'istanza corretta per volta. Se "coerente" non c'è (o non è un
        // booleano), non concludere affatto questo nodo — la rete di sicurezza P1 già esistente
        // (`CapacitaAttiveNonTerminali`) lo segnala onestamente come "controllo non concluso".
        if (!LetturaAttesaJson.ProvaLeggere(json.RootElement, "coerente", out var coerente, out var erroreCoerente))
        {
            uscita.Add(("audit", SseJson.Write(new AuditLineEvent(Ora(), "valutazione coerenza (giudice AI)", $"Errore strumento: {erroreCoerente}", false))));
            return;
        }
        _coerente = coerente;
        _motivazioniCoerenza = LeggiArrayStringhe(json.RootElement, "motivazioni");
        _incongruenzeCoerenza = LeggiArrayStringhe(json.RootElement, "incongruenze");

        // D1.3: il giudice non blocca più l'esito — quello
        // è riservato ai confronti/calcoli deterministici. Un rilievo diventa una Segnalazione o
        // un'Informazione (mai un blocco) secondo definizione.Giudice.Gravita (V32 impedisce 'bloccante'
        // al caricamento). _pipelineBloccata non viene mai impostata qui.
        //
        // Punto Policy Cliente (31 agosto 2026): stesso `InstradamentoEsito.Instrada` usato sopra per i
        // confronti — prima questo ternario (informativa→Informazioni, tutto il resto→Segnalazioni) era
        // una terza copia indipendente dello stesso concetto. Il giudice non ha mai uno stato
        // "indeterminato" nel senso dei confronti (o è coerente o non lo è): sempre statoForte: true.
        uscita.Add(("audit", SseJson.Write(new AuditLineEvent(Ora(), "valutazione coerenza (giudice AI)", coerente ? "Pass" : "Segnalato", true))));

        if (!coerente)
        {
            List<EvidenceUi>? destinazione = InstradamentoEsito.Instrada(definizione.Giudice.Gravita, statoForte: true) switch
            {
                CanaleEsito.Segnala => _segnalazioniGiudice,
                CanaleEsito.Informa => _informazioniGiudice,
                CanaleEsito.Silenzio => null, // mai raggiunto: giudice.gravita non è mai "indeterminato"
                CanaleEsito.Blocca => throw new InvalidOperationException("giudice.gravita 'bloccante' non dovrebbe mai arrivare qui — V32 lo impedisce al caricamento."),
                var altro => throw new InvalidOperationException($"Canale '{altro}' non gestito per il giudice."),
            };
            if (destinazione is not null)
            {
                var rilievi = _incongruenzeCoerenza.Count > 0 ? _incongruenzeCoerenza : _motivazioniCoerenza;
                foreach (var rilievo in rilievi)
                    destinazione.Add(new EvidenceUi("Giudice AI", rilievo));
            }
        }

        EmettiStage(uscita, CapacitaValori.Giudice, "pass", null);
    }

    private void SuVerificaCompletezzaCompletato(JsonDocument? json, List<(string, string)> uscita)
    {
        if (json is null || DaIgnorarePerBloccoPrecedente())
            return;

        // Stesso idioma corretto in tutto il file (31 agosto 2026): 'completa' assente (strumento
        // fallito) NON è "incompleta" — sarebbe un blocco fasullo con 'Mancanti:' vuoto, non un esito
        // onesto. Resta non-terminale, la rete di sicurezza P1 lo segnala come "controllo non concluso".
        if (!LetturaAttesaJson.ProvaLeggere(json.RootElement, "completa", out var completa, out var erroreCompleta))
        {
            uscita.Add(("audit", SseJson.Write(new AuditLineEvent(Ora(), "verifica completezza documentale", $"Errore strumento: {erroreCompleta}", false))));
            return;
        }
        _completa = completa;
        _mancanti = LeggiArrayStringhe(json.RootElement, "mancanti");
        _richiestiCompletezza = LeggiArrayStringhe(json.RootElement, "richiesti");
        _presentiCompletezza = LeggiArrayStringhe(json.RootElement, "presenti");
        _inattesiCompletezza = LeggiArrayStringhe(json.RootElement, "inattesi");

        var esito = completa ? "Completa" : $"Mancanti:{string.Join(",", _mancanti)}";
        uscita.Add(("audit", SseJson.Write(new AuditLineEvent(Ora(), "verifica completezza documentale", esito, completa))));

        EmettiChecklist(uscita);
    }

    /// <summary>
    /// Blocco 1b (ordine-lavoro-demo-vendibile.md, 2 settembre 2026): la checklist come elenco leggibile
    /// — variante dedotta e da quale documento, poi ogni documento richiesto col suo stato reale
    /// (presente / mancante / scaduto / in scadenza), gli inattesi in coda, separati. Emesso una sola
    /// volta, subito dopo che 'verifica_completezza' ha risposto — le scadenze sono già note a questo
    /// punto perché 'confronti' precede sempre 'calcoli-completezza' nella pipeline (spec §4.4).
    /// </summary>
    private void EmettiChecklist(List<(string, string)> uscita)
    {
        // Punto 3 (alias degli istituti): replica la STESSA prima-regola-che-combacia di
        // DefinizioneVarianteInferenza.Deduci (Istruttoria.Abstractions) — non una seconda decisione,
        // solo l'attribuzione "perché" di una decisione già presa altrove e già baked in pratica.Variante.
        var documentiPresenti = pratica.Documenti.Select(d => d.TipoDocumentoId).ToHashSet();
        string? varianteDedottaDaDocId = null;
        if (definizione.DeduzioneVariante is not null)
        {
            var regola = definizione.DeduzioneVariante.Regole.FirstOrDefault(r => documentiPresenti.Contains(r.SePresente));
            varianteDedottaDaDocId = regola?.SePresente;
        }
        var varianteDedottaDaNome = varianteDedottaDaDocId is null
            ? null
            : definizione.Documenti.FirstOrDefault(d => d.Id == varianteDedottaDaDocId)?.Nome ?? varianteDedottaDaDocId;

        var righe = _richiestiCompletezza.Select(docId =>
        {
            var docDef = definizione.Documenti.FirstOrDefault(d => d.Id == docId);
            var nome = docDef?.Nome ?? docId;
            if (!_presentiCompletezza.Contains(docId))
                return new ChecklistRigaUi(docId, nome, "mancante", null);
            if (_statiScadenzaPerDocumento.TryGetValue(docId, out var scadenza))
                return new ChecklistRigaUi(docId, nome, scadenza.Stato, scadenza.Dettaglio);
            return new ChecklistRigaUi(docId, nome, "presente", null);
        }).ToList();

        var inattesi = _inattesiCompletezza.Select(docId =>
        {
            var nome = definizione.Documenti.FirstOrDefault(d => d.Id == docId)?.Nome ?? docId;
            return new ChecklistRigaUi(docId, nome, "inatteso", null);
        }).ToList();

        var varianteNome = definizione.Varianti.FirstOrDefault(v => v.Id == pratica.Variante)?.Nome ?? pratica.Variante;
        uscita.Add(("checklist", SseJson.Write(new ChecklistEvent(pratica.Variante, varianteNome, varianteDedottaDaNome, righe, inattesi))));
    }

    private void SuEseguiCalcoloCompletato(JsonDocument? json, List<(string, string)> uscita)
    {
        if (json is null || DaIgnorarePerBloccoPrecedente())
            return;

        if (json.RootElement.TryGetProperty("uscite", out var usciteEl) && usciteEl.ValueKind == JsonValueKind.Object)
        {
            _calcoloUscite = usciteEl.EnumerateObject()
                .Where(p => p.Value.ValueKind is JsonValueKind.Number)
                .ToDictionary(p => p.Name, p => p.Value.GetDecimal());
        }
        _calcoloMotivo = json.RootElement.TryGetProperty("motivo", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null;

        uscita.Add(("audit", SseJson.Write(new AuditLineEvent(
            Ora(), "esecuzione calcolo di dominio", _calcoloMotivo ?? "OK", _calcoloMotivo is null))));

        EmettiCalcolo(json, uscita);
    }

    /// <summary>
    /// Blocco 2a/2b (ordine-lavoro-demo-vendibile.md, 2 settembre 2026): la catena di calcolo esiste già
    /// (<c>QuotaCedibileCalculator.Calcola</c> la produce, <c>EseguiCalcoloTool</c> la serializza) — qui
    /// si legge ciò che il JSON già porta, mai ricalcolato. 'origine' (Blocco 2b, nuovo) è il nome del
    /// documento risolto da <c>EseguiCalcoloTool</c> via <c>ConsolidamentoPratica.ValoriPerCampo</c> per
    /// i passaggi di ingresso — un array di id documento, risolti qui ai loro nomi leggibili; assente
    /// (null/vuoto) per un passaggio calcolato, reso esplicitamente come "calcolato" (mai un'origine
    /// vuota — Blocco 2, criterio: "nessun numero appare senza origine").
    /// </summary>
    private void EmettiCalcolo(JsonDocument json, List<(string, string)> uscita)
    {
        if (!json.RootElement.TryGetProperty("passaggi", out var passaggiEl) || passaggiEl.ValueKind != JsonValueKind.Array)
            return;

        var calcoloId = json.RootElement.TryGetProperty("calcolo_id", out var cidEl) ? cidEl.GetString() ?? "" : "";
        var righe = new List<PassaggioCalcoloUi>();
        foreach (var p in passaggiEl.EnumerateArray())
        {
            var nome = p.TryGetProperty("Nome", out var n) ? n.GetString() ?? "" : "";
            var descrizione = p.TryGetProperty("Descrizione", out var d) ? d.GetString() ?? "" : "";
            var valore = p.TryGetProperty("Valore", out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDecimal() : 0m;

            var origine = "calcolato";
            if (p.TryGetProperty("origine", out var o) && o.ValueKind == JsonValueKind.Array)
            {
                var nomiDocumenti = o.EnumerateArray()
                    .Select(e => e.GetString())
                    .Where(id => id is not null)
                    .Select(id => definizione.Documenti.FirstOrDefault(dd => dd.Id == id)?.Nome ?? id!)
                    .Distinct()
                    .ToList();
                if (nomiDocumenti.Count == 1)
                    origine = nomiDocumenti[0];
                else if (nomiDocumenti.Count > 1)
                    origine = $"{nomiDocumenti[0]}, corroborato da {string.Join(", ", nomiDocumenti.Skip(1))}";
            }

            righe.Add(new PassaggioCalcoloUi(nome, descrizione, valore.ToString("0.00", CultureInfo.InvariantCulture), origine));
        }

        var usciteUi = (_calcoloUscite ?? new Dictionary<string, decimal>())
            .ToDictionary(kv => kv.Key, kv => kv.Value.ToString("0.00", CultureInfo.InvariantCulture));

        uscita.Add(("calcolo", SseJson.Write(new CalcoloEvent(calcoloId, righe, usciteUi, _calcoloMotivo))));
    }

    private void FinalizzaEstrazioneSeNecessario(List<(string, string)> uscita)
    {
        if (!_extractionStarted || _pipelineBloccata || _estrazioneFinalizzata)
            return;

        _estrazioneFinalizzata = true;
        uscita.Add(("audit", SseJson.Write(new AuditLineEvent(Ora(), "documenti estratti · campi + confidenza", "OK", true))));

        if (_illeggibile)
        {
            _pipelineBloccata = true;
            _turnBloccoInsorto ??= _turnCorrente;
            EmettiStage(uscita, CapacitaValori.Ingresso, "block", _illeggibileDettaglio);
            // D11 (21 settembre 2026): anche `estrazione` è già in `work`; senza uno stato terminale la rete di
            // sicurezza di EmettiEsito la scambiava per un controllo fallito e accodava «Errore — controllo non concluso».
            EmettiStage(uscita, CapacitaValori.Estrazione, "block", _illeggibileDettaglio);
            return;
        }
        EmettiStage(uscita, CapacitaValori.Ingresso, "pass", null);
        EmettiStage(uscita, CapacitaValori.Estrazione, "pass", null);

        uscita.Add(("audit", SseJson.Write(new AuditLineEvent(Ora(), "controlli formali (checksum)", _formatoNonValido ? "Formato non valido" : "OK", !_formatoNonValido))));
        if (_formatoNonValido)
        {
            _pipelineBloccata = true;
            _turnBloccoInsorto ??= _turnCorrente;
            EmettiStage(uscita, CapacitaValori.Validatori, "block", _formatoNonValidoDettaglio);
            return;
        }
        EmettiStage(uscita, CapacitaValori.Validatori, "pass", null);
    }

    private void FinalizzaCalcoliSeNecessario(List<(string, string)> uscita)
    {
        if (_calcoliEmesso || DaIgnorarePerBloccoPrecedente() || _calcoliAttesi.Count == 0)
            return;
        FinalizzaCalcoliSeCompleto(uscita);
    }

    private void FinalizzaCalcoliSeCompleto(List<(string, string)> uscita)
    {
        if (_calcoliEmesso || DaIgnorarePerBloccoPrecedente())
            return;
        if (_calcoliAttesi.Count == 0 || !_calcoliAttesi.SetEquals(_calcoliCompletati.Intersect(_calcoliAttesi)))
            return;

        _calcoliEmesso = true;
        var incompleta = _completa == false;
        var nonFavorevole = _calcoloMotivo is not null;

        if (incompleta || nonFavorevole)
        {
            _pipelineBloccata = true;
            _turnBloccoInsorto ??= _turnCorrente;
            var dettaglio = incompleta
                ? $"documenti mancanti: {string.Join(", ", _mancanti)}"
                : _calcoloMotivo;
            EmettiStage(uscita, CapacitaValori.CalcoliCompletezza, "block", dettaglio);
        }
        else
        {
            EmettiStage(uscita, CapacitaValori.CalcoliCompletezza, "pass", null);
        }
    }

    private void EmettiEsito(List<(string, string)> uscita)
    {
        FinalizzaEstrazioneSeNecessario(uscita);
        FinalizzaCalcoliSeNecessario(uscita);

        // Diagnosi P1, riarmata in Tappa 1.2c
        // — due scenari distinti, che la vecchia guardia unica
        // `if (!_pipelineBloccata)` confondeva in uno:
        //  (A) "Nodo grigio" — un controllo dichiarato attivo mai nemmeno dispatchato, e la pipeline
        //      non si è mai bloccata altrove: nessuna spiegazione legittima, va sempre segnalato.
        //      Copre anche un giro senza alcun blocco che pure omette un controllo obbligatorio.
        //  (B) "Spinner eterno" — un controllo arrivato a "work" (dispatchato, spesso perché
        //      l'orchestratore dispatcha più tool dello stesso turno in parallelo) ma mai risolto per
        //      davvero — uno strumento fallito (LetturaAttesaJson non trova la proprietà attesa) o un
        //      turno la cui esecuzione si è interrotta. Dopo la correzione "controllo non concluso" (1
        //      settembre 2026, vedi `DaIgnorarePerBloccoPrecedente`) un fratello di batch il cui
        //      risultato è arrivato regolarmente NON finisce più qui — viene elaborato ed emette il
        //      proprio stage terminale come chiunque altro. Deve essere segnalato ANCHE a pipeline già
        //      bloccata, altrimenti la stessa correzione che impedisce a un blocco di "non fermarsi
        //      davvero" nasconde il nodo appeso invece di dichiararlo.
        // Una capacità mai avviata DOPO che la pipeline si era già bloccata legittimamente altrove non
        // ricade in nessuno dei due casi (short-circuit atteso, non un bug) — e non può comunque
        // succedere: SuDispatch esce subito se `_pipelineBloccata`, quindi nessuna nuova capacità entra
        // in "work" una volta bloccata la pipeline.
        var nonTerminali = _pipelineBloccata
            ? _capacitaAvviate
                .Where(cap => !_capacitaTerminali.Contains(cap))
                .Select(cap => (Capacita: cap, Nome: definizione.Pipeline.First(p => p.Capacita == cap).Nome))
                .ToList()
            : CapacitaAttiveNonTerminali();

        if (nonTerminali.Count > 0)
        {
            _pipelineBloccata = true;
            _nodiNonRisolti = nonTerminali.Select(n => n.Nome).ToList();
            foreach (var (capacita, nome) in nonTerminali)
                EmettiStage(uscita, capacita, "block", $"{nome}: controllo dichiarato ma mai concluso in questa esecuzione");
            uscita.Add(("audit", SseJson.Write(new AuditLineEvent(Ora(), "controlli attivi conclusi", $"Non concluso:{string.Join(",", _nodiNonRisolti)}", false))));
        }

        EmettiStage(uscita, CapacitaValori.Decisione, "pass", null);
        uscita.Add(("audit", SseJson.Write(new AuditLineEvent(Ora(), "esito tracciato", "Sospeso per approvazione umana", true))));

        var (cls, title, reason, evidence, segnalazioni, informazioni) = DerivaEsito();
        uscita.Add(("outcome", SseJson.Write(new OutcomeEvent(cls, title, reason, evidence, Segnalazioni: segnalazioni, Informazioni: informazioni))));
    }

    /// <summary>
    /// F2.4 (22/09): le regole di derivazione (D1.3, Punto 3, "esito uno cause tutte"...) si sono
    /// spostate in <see cref="GECO.Omni.Istruttoria.Core.Esito.DerivatoreEsito"/> (Istruttoria.Core) —
    /// porto letterale di quello che questo metodo faceva, ora condiviso con il futuro orchestratore
    /// deterministico (F2.5). Qui restano solo due cose: comporre lo <c>StatoIstruttoria</c> dai campi
    /// privati che questo traduttore accumula dallo stream, e tradurre <c>EsitoIstruttoria</c> (tipi di
    /// libreria) nelle forme SSE (<c>EvidenceUi</c>, <c>Cls</c> come stringa "green"/"amber"/"red") —
    /// quello resta specifico di questo host, non della libreria.
    /// </summary>
    private (string Cls, string Title, string Reason, IReadOnlyList<EvidenceUi> Evidence, IReadOnlyList<EvidenceUi> Segnalazioni, IReadOnlyList<EvidenceUi> Informazioni) DerivaEsito()
    {
        var stato = new GECO.Omni.Istruttoria.Core.Esito.StatoIstruttoria(
            Illeggibile: _illeggibile, IlleggibileDettaglio: _illeggibileDettaglio,
            FormatoNonValido: _formatoNonValido, FormatoNonValidoDettaglio: _formatoNonValidoDettaglio,
            ConfrontoBloccante: _confrontoBloccante,
            CauseBloccanti: _causeBloccanti.Select(c => new GECO.Omni.Istruttoria.Core.Esito.CausaBloccante(c.Nome, c.Dettaglio, c.Famiglia)).ToList(),
            ConfrontoEvidenza: AEvidenzaEsito(_confrontoEvidenza),
            NodiNonRisolti: _nodiNonRisolti,
            AmlMatch: _amlMatch, AmlLivello: _amlLivello, AmlMotivo: _amlMotivo,
            Completa: _completa, Mancanti: _mancanti,
            CalcoloMotivo: _calcoloMotivo, CalcoloUscite: _calcoloUscite,
            FascicoloGenerato: _fascicoloGenerato, TestoFinaleAgente: _testoFinaleAgente,
            FonteUnica: _fonteUnica, CampiFonteUnica: _campiFonteUnica,
            SegnalazioniGiudice: AEvidenzaEsito(_segnalazioniGiudice), InformazioniGiudice: AEvidenzaEsito(_informazioniGiudice),
            SegnalazioniConfronti: AEvidenzaEsito(_segnalazioniConfronti), InformazioniConfronti: AEvidenzaEsito(_informazioniConfronti),
            SegnalazioniValidatori: AEvidenzaEsito(_segnalazioniValidatori), InformazioniValidatori: AEvidenzaEsito(_informazioniValidatori),
            DisaccordiInformativi: AEvidenzaEsito(_disaccordiInformativi),
            SegnalazioniCampiObbligatori: AEvidenzaEsito(_segnalazioniCampiObbligatori), InformazioniCampiObbligatori: AEvidenzaEsito(_informazioniCampiObbligatori));

        var esito = GECO.Omni.Istruttoria.Core.Esito.DerivatoreEsito.Deriva(stato);
        var cls = esito.Cls switch
        {
            GECO.Omni.Istruttoria.Core.Esito.ClasseEsito.Verde => "green",
            GECO.Omni.Istruttoria.Core.Esito.ClasseEsito.Ambra => "amber",
            GECO.Omni.Istruttoria.Core.Esito.ClasseEsito.Rosso => "red",
            var altro => throw new InvalidOperationException($"ClasseEsito '{altro}' non tradotta — vocabolario chiuso, un valore nuovo richiede una riga qui."),
        };

        return (cls, esito.Title, esito.Reason, AEvidenceUi(esito.Evidence), AEvidenceUi(esito.Segnalazioni), AEvidenceUi(esito.Informazioni));
    }

    private static IReadOnlyList<GECO.Omni.Istruttoria.Core.Esito.EvidenzaEsito> AEvidenzaEsito(IEnumerable<EvidenceUi> lista) =>
        lista.Select(e => new GECO.Omni.Istruttoria.Core.Esito.EvidenzaEsito(e.K, e.V)).ToList();

    private static IReadOnlyList<EvidenceUi> AEvidenceUi(IEnumerable<GECO.Omni.Istruttoria.Core.Esito.EvidenzaEsito> lista) =>
        lista.Select(e => new EvidenceUi(e.Chiave, e.Valore)).ToList();

    /// <summary>Legge il riquadro (spec §4.3/Fase 5, opzionale — <c>null</c> quando la posizione non è disponibile, D4) dal JSON di <c>estrai_documento</c> per U5 (valore cliccabile → apre il documento alla pagina giusta, Fase 7).</summary>
    private static ProvenienzaUi? LeggiProvenienza(JsonElement campo, string documentoId)
    {
        if (!campo.TryGetProperty("riquadro", out var r) || r.ValueKind != JsonValueKind.Object)
            return null;

        int? Intero(string nome) => r.TryGetProperty(nome, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : null;
        double? Decimale(string nome) => r.TryGetProperty(nome, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

        return new ProvenienzaUi(documentoId, Intero("pagina"), Decimale("x"), Decimale("y"), Decimale("w"), Decimale("h"));
    }

    private static string Ora() => DateTimeOffset.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);

    private static JsonDocument? ProvaFarParse(string json)
    {
        try { return JsonDocument.Parse(json); }
        catch (JsonException) { return null; }
    }

    private static IReadOnlyList<string> LeggiArrayStringhe(JsonElement root, string proprieta)
    {
        if (!root.TryGetProperty(proprieta, out var el) || el.ValueKind != JsonValueKind.Array)
            return [];
        return el.EnumerateArray().Select(e => e.GetString() ?? "").Where(s => s.Length > 0).ToList();
    }
}
