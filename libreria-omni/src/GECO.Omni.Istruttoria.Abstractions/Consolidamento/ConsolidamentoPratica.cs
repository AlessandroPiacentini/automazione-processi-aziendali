using System.Globalization;
using System.Text.RegularExpressions;

namespace GECO.Omni.Istruttoria;

/// <summary>
/// Trasforma i campi grezzi (stringa) di una <see cref="PraticaGenerica"/> nelle forme che i motori
/// puri (<see cref="ConfrontoEngine"/>, <c>CalcoloRunner</c>, <c>Valutatore</c> — tutti in questo
/// stesso progetto) si aspettano. È essa stessa una funzione pura (nessun LLM, filesystem o YAML) —
/// un adattatore fra il modello di persistenza dei tool e i motori, non un motore esso stesso.
/// <para>
/// <b>Spostata da <c>Istruttoria.Tools</c> a qui (F2.1, 22/09):</b> il motore deterministico di prodotto
/// (<c>DerivatoreEsito</c>/<c>StatoIstruttoria</c>, fase 2) vive in <c>Istruttoria.Core</c> e ha bisogno
/// di questo consolidamento tanto quanto <c>Istruttoria.Tools</c> — stesso motivo, stesso posto, della
/// "Correzione architetturale dopo la Fase 3" che ha già spostato qui `ConfrontoEngine`/`CalcoloRunner`/
/// `Espressioni/`: funzioni pure condivise da Tools (ports-only, non deve mai referenziare Core) e da
/// Core stanno in Abstractions, non in uno dei due. Namespace piatto <c>GECO.Omni.Istruttoria</c>
/// (invariato, non <c>.Consolidamento</c>): stessa convenzione del resto del progetto — è anche ciò che
/// permette a `Istruttoria.Tools`/`Istruttoria.Core` di vederla senza <c>using</c> esplicito.
/// </para>
/// <para>
/// <b>Pubblica dalla separazione dei repository (F1.2):</b> i test di corpus e di parita' del prodotto CQS, che vivono in un
/// altro repository e consumano questa libreria come pacchetto, la usano direttamente; prima era <c>internal</c> con
/// <c>InternalsVisibleTo</c> verso i test. Ogni membro pubblico e' documentato e fa parte del contratto della libreria.
/// </para>
/// </summary>
public static class ConsolidamentoPratica
{
    /// <summary>
    /// Ogni valore grezzo dello stesso nome logico di campo, per documento — input di
    /// <c>ConfrontoEngine</c> per i confronti tolleranza/uguaglianza. Punto 3
    ///: proietta anche i concetti canonici della
    /// definizione (<see cref="DefinizioneFascicolo.ConcettiCanonici"/>) sotto il loro nome logico —
    /// <c>MontanteFinanziamento</c> raccoglie così sia <c>Secci.ImportoTotaleCredito</c> sia
    /// <c>AllegatoB1Noipa.ImportoFinanziamento</c>, e un <c>confronti[]</c> dichiarato su quel nome (o
    /// il Punto 0, se non ce n'è uno) li tratta come se fossero lo stesso campo — perché lo sono, solo
    /// scritti col nome del documento che li porta. I nomi originali restano invariati nel risultato,
    /// mai sostituiti: un confronto dichiarato sul nome reale di un documento continua a funzionare
    /// com'era.
    /// </summary>
    public static Dictionary<string, IReadOnlyList<ValoreDocumento>> ValoriPerCampo(PraticaGenerica pratica, DefinizioneFascicolo definizione)
    {
        var risultato = new Dictionary<string, List<ValoreDocumento>>();
        foreach (var documento in pratica.Documenti)
        {
            foreach (var campo in documento.Campi)
            {
                if (campo.Valore is null)
                    continue;
                if (!risultato.TryGetValue(campo.Nome, out var lista))
                    risultato[campo.Nome] = lista = [];
                lista.Add(new ValoreDocumento(documento.TipoDocumentoId, campo.Valore));
            }
        }

        foreach (var concetto in definizione.ConcettiCanonici)
        {
            foreach (var alias in concetto.Da)
            {
                var documento = pratica.Documenti.FirstOrDefault(d => d.TipoDocumentoId == alias.DocumentoId);
                var campo = documento?.Campi.FirstOrDefault(c => c.Nome == alias.Campo && c.Valore is not null);
                if (campo is null)
                    continue;
                if (!risultato.TryGetValue(concetto.Nome, out var lista))
                    risultato[concetto.Nome] = lista = [];
                lista.Add(new ValoreDocumento(documento!.TipoDocumentoId, campo.Valore!));
            }
        }

        return risultato.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<ValoreDocumento>)kv.Value);
    }

    /// <summary>
    /// Un valore consolidato per nome di campo (il primo non-null incontrato, tipizzato secondo lo
    /// schema) — contesto per <c>ConfrontoEngine</c>/espressioni. <paramref name="policyCliente"/>
    ///:
    /// risolve i due derivati calcolati da <see cref="AggiungiCampiDerivati"/> — <c>null</c> ricade sui
    /// default di sempre, mai un errore (questo metodo non fallisce mai il caricamento, a differenza di
    /// <c>DefinizioneLoader</c> — un derivato è calcolato a runtime, non dichiarato in YAML).
    /// </summary>
    public static Dictionary<string, Valore> ContestoEspressioni(PraticaGenerica pratica, DefinizioneFascicolo definizione, PolicyClienteRisolta? policyCliente = null)
    {
        var schema = new DefinizioneSchemaProvider(definizione);
        var contesto = new Dictionary<string, Valore>
        {
            ["variante"] = Valore.DiStringa(pratica.Variante),
            ["n_documenti"] = Valore.DiDecimale(pratica.Documenti.Count),
            // Punto 2: fatto della pratica, mai
            // ricalcolato qui — vedi PraticaGenerica.DataIstruttoria per il perché.
            ["DataIstruttoria"] = Valore.DiData(pratica.DataIstruttoria),
        };

        var tuttiCampi = pratica.Documenti.SelectMany(d => d.Campi).Where(c => c.Valore is not null).ToList();
        if (tuttiCampi.Count > 0)
            contesto["min_confidenza"] = Valore.DiDecimale((decimal)tuttiCampi.Min(c => c.Confidence));

        contesto["campo_critico_senza_corroborazione"] = Valore.DiBooleano(CampiCriticiSenzaCorroborazione(pratica, definizione).Count > 0);

        foreach (var nomeCampo in tuttiCampi.Select(c => c.Nome).Distinct())
        {
            var primo = tuttiCampi.First(c => c.Nome == nomeCampo);
            var tipo = schema.Campo(nomeCampo)?.Tipo;
            contesto[nomeCampo] = ValoreDaStringa(primo.Valore, tipo);
        }

        // Punto 3: i concetti canonici (stesso fatto,
        // nomi diversi su documenti diversi — MontanteFinanziamento da Secci.ImportoTotaleCredito o
        // AllegatoB1Noipa.ImportoFinanziamento) non compaiono in tuttiCampi (non sono un nome REALE di
        // nessun documento) — risolti qui, "primo valore trovato fra gli alias", tipizzati secondo lo
        // schema del CAMPO REALE che lo ha prodotto (il concetto canonico non ha un tipo dichiarato suo:
        // eredita quello del documento che lo alimenta davvero).
        foreach (var concetto in definizione.ConcettiCanonici)
        {
            foreach (var alias in concetto.Da)
            {
                var documento = pratica.Documenti.FirstOrDefault(d => d.TipoDocumentoId == alias.DocumentoId);
                var campo = documento?.Campi.FirstOrDefault(c => c.Nome == alias.Campo && c.Valore is not null);
                if (campo is null)
                    continue;
                contesto[concetto.Nome] = ValoreDaStringa(campo.Valore, schema.Campo(alias.Campo)?.Tipo);
                break;
            }
        }

        // Punto 0: il ciclo sopra ha appena
        // scelto "il primo valore non-null incontrato" per ogni campo, senza sapere se gli altri
        // documenti che lo dichiarano sono d'accordo. Per i campi dove NON lo sono (verificato su
        // valori normalizzati, non sulla stringa grezza), quel valore non è mai affidabile per un
        // calcolo/espressione — sovrascritto a Indeterminato, mai lasciato passare in silenzio.
        // La segnalazione al chiamante (blocco su campo critico, informazione su campo non critico)
        // è compito di chi invoca questo metodo (`ValutaConfrontiTool`, che chiama anche
        // `RilevaDisaccordi` direttamente per l'evidenza) — qui si protegge solo il valore stesso.
        foreach (var disaccordo in RilevaDisaccordi(pratica, definizione))
            contesto[disaccordo.Campo] = Valore.Indeterminato;

        AggiungiCampiDerivati(contesto, policyCliente);
        return contesto;
    }

    /// <summary>
    /// Un campo dichiarato su più documenti, senza un <c>confronti[]</c> di tipo uguaglianza/tolleranza
    /// che lo copra, dove i valori letti non concordano (Punto 0, `ORDINE-LAVORO-PRODOTTO-CQS.md`,
    /// 2026-08-31 — Opzione B). Un campo già coperto da un confronto dichiarato non compare mai qui:
    /// quel confronto lo valuta già con la propria tolleranza/normalizzazione e la propria gravità, e —
    /// se bloccante — la sua violazione ha già priorità sull'esito finale prima che un eventuale calcolo
    /// a valle (che userebbe comunque un valore scelto arbitrariamente) possa mai emergere. Questo
    /// meccanismo è la rete di sicurezza specificamente per i campi SCOPERTI, non un doppione.
    /// </summary>
    public sealed record DisaccordoCampo(string Campo, bool Critico, IReadOnlyList<ValoreDocumento> Valori);

    /// <summary>
    /// Rileva i campi multi-documento in disaccordo e non coperti da un confronto dichiarato. Il
    /// discriminante <c>Critico</c> viene dal vocabolario già esistente (<c>campi[].critico</c>) — un
    /// disaccordo su un campo critico è lo stesso scenario di P0 (un dato che decide l'esito, letto in
    /// modo diverso da due documenti), non una semplice impossibilità di calcolo.
    /// </summary>
    public static IReadOnlyList<DisaccordoCampo> RilevaDisaccordi(PraticaGenerica pratica, DefinizioneFascicolo definizione)
    {
        var schema = new DefinizioneSchemaProvider(definizione);
        var campiConConfronto = definizione.Confronti
            .Where(c => c.Tipo is TipoConfrontoValori.Uguaglianza or TipoConfrontoValori.Tolleranza)
            .Select(c => c.Campo)
            .Where(c => c is not null)
            .ToHashSet();
        var nomiCritici = definizione.Documenti.SelectMany(d => d.Campi).Where(c => c.Critico).Select(c => c.Nome).ToHashSet();

        var risultato = new List<DisaccordoCampo>();
        foreach (var (campo, valori) in ValoriPerCampo(pratica, definizione))
        {
            if (valori.Count < 2 || campiConConfronto.Contains(campo) || definizione.EsclusiDaConfrontoAutomatico.Contains(campo))
                continue;

            // Correzione 2026-08-31: prima confrontava le stringhe
            // grezze (decimale-o-esatto), ignaro del tipo dichiarato — un campo tipo: date con
            // "2021-09-26" su un documento e "26/09/2021" su un altro (la stessa data, due formati
            // legittimi osservati sul corpus reale) risultava "in disaccordo" per costruzione: rumore
            // sistematico sul canale Informazioni. ComparatoreValori è lo stesso confronto tipo-aware
            // usato da ConfrontoEngine per i confronti uguaglianza dichiarati — un concetto, un posto
            // solo: se restassero due nozioni di "uguale" divergerebbero prima o poi (stessa lezione
            // dell'aritmetica finita nel giudice, D1.3). Nessuna normalizzazione dichiarata da riusare
            // qui (il campo non ha un confronto — per costruzione, altrimenti non saremmo in questo
            // ciclo): normalizza: null, cioè confronto testuale esatto per tutto ciò che non è
            // data/decimale.
            var tipoCampo = schema.Campo(campo)?.Tipo;
            var riferimento = valori[0].Valore;
            var discordanti = valori.Skip(1)
                .Any(v => !ComparatoreValori.ValoriEquivalenti(riferimento, v.Valore, tipoCampo, normalizza: null));

            if (discordanti)
                risultato.Add(new DisaccordoCampo(campo, nomiCritici.Contains(campo), valori));
        }
        return risultato.OrderBy(d => d.Campo, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// D1.3: due campi derivati, mai estratti da un
    /// documento, che i nuovi confronti deterministici usano al posto di far "ragionare" un LLM su
    /// aritmetica/date (rubrica giudice v1.0.0 → v1.1.0). Aggiunti al contesto già consolidato — non
    /// rileggono i documenti, riusano <c>DataAssunzione</c>/<c>PeriodoCompetenza</c>/<c>NumeroMensilita</c>
    /// già presenti dal loop sopra.
    ///
    /// <para>
    /// Punto Policy Cliente, Tappa B gruppi 3-4:
    /// <paramref name="policyCliente"/> risolve <c>numero_mensilita_assunte_fallback</c>/
    /// <c>margine_sicurezza_giorni_scadenza</c> (gruppo 4) e <c>soglia_coerenza_reddito_pensione</c>/
    /// <c>fattore_tfr_plausibile</c> (gruppo 3 — puramente di policy, non dipendono da nessun campo
    /// estratto) — tutte manopole di prodotto, `data/policy/cqs.yaml`. Assente (<c>null</c>, o manopola
    /// non presente in <c>Valori</c>) ricade sul default di sempre per ciascuna, MAI un valore diverso
    /// in silenzio (<see cref="RisolviValorePolicy"/>). A differenza di V37/V39 (`DefinizioneLoader`),
    /// qui l'assenza non è un errore di caricamento: un derivato è calcolato ad ogni run, non dichiarato
    /// in YAML — non c'è un "caricamento" da far fallire.
    /// </para>
    /// </summary>
    private static void AggiungiCampiDerivati(Dictionary<string, Valore> contesto, PolicyClienteRisolta? policyCliente)
    {
        // NumeroMensilitaEffettive: sempre valorizzato (ha un fallback esplicito) — a differenza di
        // AnniServizio sotto, che deve restare assente quando non calcolabile. Verificato sul corpus
        // reale: il fallback non è oggi esercitato da
        // nessun fascicolo (dipendente-pubblico non ha affatto questo documento in checklist).
        var mensilitaAssunte = RisolviValorePolicy(policyCliente, "numero_mensilita_assunte_fallback", 13m);
        var numeroMensilita = contesto.TryGetValue("NumeroMensilita", out var nm) && nm.Tipo == TipoValore.Decimale
            ? nm.Decimale!.Value
            : mensilitaAssunte;
        contesto["NumeroMensilitaEffettive"] = Valore.DiDecimale(numeroMensilita);

        // AnniServizio: assente (non zero, non un valore inventato — punto 6, ORDINE-LAVORO-PRODOTTO-CQS.md,
        // 2026-08-30) quando DataAssunzione manca o PeriodoCompetenza non è testo interpretabile come
        // "MeseInItaliano AAAA". Un derivato calcolato male è la stessa classe di difetto di
        // un'immagine letta come testo — meglio assente che sbagliato in silenzio.
        // Punto 1 (2026-08-31): DataAssunzione è ora TipoValore.Data (ValoreDaStringa la normalizza già),
        // non più Stringa da ri-analizzare qui — un solo posto interpreta "tipo: date".
        if (contesto.TryGetValue("DataAssunzione", out var da) && da.Tipo == TipoValore.Data
            && contesto.TryGetValue("PeriodoCompetenza", out var pc) && pc.Tipo == TipoValore.Stringa
            && ParsaPeriodoMensile(pc.Stringa!) is { } periodoCompetenza)
        {
            var giorni = periodoCompetenza.DayNumber - da.Data!.Value.DayNumber;
            contesto["AnniServizio"] = Valore.DiDecimale(giorni / 365.25m);
        }

        // Punto 2: "quanti giorni di validità residua
        // servono perché una comunicazione di cedibilità/documento non sia solo tecnicamente valido ma
        // anche prudenzialmente accettabile" è una scelta commerciale dell'istituto, non una norma — un
        // istituto può legittimamente rifiutare una pratica con 3 giorni di validità residua perché
        // scadrebbe prima che torni il benestare. Stesso trattamento di NumeroMensilitaEffettive sopra:
        // PROVVISORIO, valore di policy Livello 2 non ancora esposto come scelta cliente (Tappa 3) — un
        // margine violato è sempre una SEGNALAZIONE (gravità attenzione nei confronti che lo usano), mai
        // un blocco: il documento è ancora tecnicamente valido, è la prudenza dell'istituto a dire che
        // non basta.
        // Punto Policy Cliente, Tappa B gruppo 4 (31 agosto 2026): sorgente ora `policyCliente`
        // (manopola `margine_sicurezza_giorni_scadenza`, `data/policy/cqs.yaml`) invece della costante
        // fissa di prima — stesso default (0), stessa forma di derivato (calcolato ad ogni run, non
        // dichiarato in YAML: la manopola stessa vive nel prodotto, non qui).
        var margineSicurezzaGiorniScadenza = RisolviValorePolicy(policyCliente, "margine_sicurezza_giorni_scadenza", 0m);
        contesto["MargineSicurezzaGiorniScadenza"] = Valore.DiDecimale(margineSicurezzaGiorniScadenza);

        // Punto Policy Cliente, Tappa B gruppo 3 (31 agosto 2026): due simboli PURAMENTE di policy —
        // a differenza dei derivati sopra, non dipendono da nessun campo estratto, solo dalla soglia in
        // vigore. Dichiarati in VocabolarioEspressioni.VariabiliContesto da Tappa A, in attesa di questo
        // momento; referenziati (mai come letterale) dalle espressioni di coerenza-reddito-pensione/
        // tfr-plausibile in prodotti/cqs.yaml — stesso canale, stesso idioma, nessun meccanismo nuovo.
        contesto["SogliaCoerenzaRedditoPensione"] = Valore.DiDecimale(RisolviValorePolicy(policyCliente, "soglia_coerenza_reddito_pensione", 0.15m));
        contesto["FattoreTfrPlausibile"] = Valore.DiDecimale(RisolviValorePolicy(policyCliente, "fattore_tfr_plausibile", 3.0m));
    }

    /// <summary>
    /// Un valore di manopola risolto da <paramref name="policyCliente"/>, o <paramref name="predefinito"/>
    /// se <paramref name="policyCliente"/> è <c>null</c> o non valorizza <paramref name="chiave"/> — mai
    /// <c>Dictionary.GetValueOrDefault(chiave)</c> da solo, che per un dizionario di <c>decimal</c>
    /// restituirebbe silenziosamente <c>0m</c> (il default del tipo) invece del default di prodotto.
    /// </summary>
    private static decimal RisolviValorePolicy(PolicyClienteRisolta? policyCliente, string chiave, decimal predefinito) =>
        policyCliente is not null && policyCliente.Valori.TryGetValue(chiave, out var valore) ? valore : predefinito;

    private static readonly IReadOnlyDictionary<string, int> MesiItaliani = new Dictionary<string, int>
    {
        ["gennaio"] = 1, ["febbraio"] = 2, ["marzo"] = 3, ["aprile"] = 4, ["maggio"] = 5, ["giugno"] = 6,
        ["luglio"] = 7, ["agosto"] = 8, ["settembre"] = 9, ["ottobre"] = 10, ["novembre"] = 11, ["dicembre"] = 12,
    };

    private static readonly Regex PeriodoMensileTestualeRegex = new(@"^\s*([A-Za-zàèéìòù]+)\s+(\d{4})\s*$", RegexOptions.Compiled);
    private static readonly Regex PeriodoMensileNumericoRegex = new(@"^\s*(\d{1,2})/(\d{4})\s*$", RegexOptions.Compiled);
    private static readonly Regex PeriodoMensileIsoRegex = new(@"^\s*(\d{4})-(\d{1,2})\s*$", RegexOptions.Compiled);

    /// <summary>
    /// D13 (`07-roadmap-work-package.md`, F2.6): interpreta un <c>PeriodoCompetenza</c> testuale come il
    /// primo giorno di quel mese, in uno di tre formati — mai un tentativo parziale, l'intera stringa
    /// deve combaciare esattamente uno dei tre. Prima di questa correzione solo "MeseInItaliano AAAA"
    /// era accettato ("Febbraio 2026" — anche "FEBBRAIO 2026": il confronto sul nome del mese è già
    /// case-insensitive) e un estrattore che scrive "02/2026"/"2026-02" lasciava <c>AnniServizio</c>
    /// sempre assente, non per un dato mancante ma per un formato non previsto.
    /// </summary>
    /// <returns>Il primo giorno del mese interpretato, o <c>null</c> se il testo non rispetta nessuno dei tre formati — mai un valore inventato.</returns>
    private static DateOnly? ParsaPeriodoMensile(string testo)
    {
        var testuale = PeriodoMensileTestualeRegex.Match(testo);
        if (testuale.Success && MesiItaliani.TryGetValue(testuale.Groups[1].Value.ToLowerInvariant(), out var meseTestuale))
            return new DateOnly(int.Parse(testuale.Groups[2].Value, CultureInfo.InvariantCulture), meseTestuale, 1);

        var numerico = PeriodoMensileNumericoRegex.Match(testo);
        if (numerico.Success && MeseValido(numerico.Groups[1].Value, out var meseNumerico))
            return new DateOnly(int.Parse(numerico.Groups[2].Value, CultureInfo.InvariantCulture), meseNumerico, 1);

        var iso = PeriodoMensileIsoRegex.Match(testo);
        if (iso.Success && MeseValido(iso.Groups[2].Value, out var meseIso))
            return new DateOnly(int.Parse(iso.Groups[1].Value, CultureInfo.InvariantCulture), meseIso, 1);

        return null;
    }

    /// <summary>Un numero di mese testuale (1-2 cifre) valido (1-12) — un "13" o "00" numerico non è un formato diverso, è un mese che non esiste.</summary>
    private static bool MeseValido(string testo, out int mese)
    {
        mese = int.Parse(testo, CultureInfo.InvariantCulture);
        return mese is >= 1 and <= 12;
    }

    /// <summary>Un valore decimale consolidato per nome di campo (il primo non-null e parseable) — input di <c>CalcoloRunner</c>.</summary>
    public static Dictionary<string, decimal?> ValoriDecimaliConsolidati(PraticaGenerica pratica, DefinizioneFascicolo? definizione = null)
    {
        var risultato = new Dictionary<string, decimal?>();
        foreach (var campo in pratica.Documenti.SelectMany(d => d.Campi))
        {
            if (risultato.ContainsKey(campo.Nome) || campo.Valore is null)
                continue;
            if (ComparatoreValori.ProvaAnalizzaDecimale(campo.Valore) is { } valore)
                risultato[campo.Nome] = valore;
        }

        // Blocco B (ordine di lavoro CQS, 1 settembre 2026): questo metodo risolveva SOLO i nomi di
        // campo reali — a differenza di ValoriPerCampo/ContestoEspressioni (sopra), non proiettava mai
        // i ConcettiCanonici, perché non riceveva nemmeno la definizione. Un calcolo (es. quota-cedibile,
        // Cqs.Core) non poteva quindi mai vedere il valore di un concetto canonico come "netto-mensile"
        // (data/definizioni/comune/documenti.yaml) — il pezzo mancante per cui il dipendente pubblico
        // non aveva alcun reddito netto disponibile per il calcolo, pur avendolo in EstrattoConto sotto
        // un nome diverso (AccreditoRicorrente). 'definizione' opzionale (default null, comportamento
        // invariato per ogni chiamante che non la passa) per non rompere altri consumatori.
        if (definizione is not null)
        {
            foreach (var concetto in definizione.ConcettiCanonici)
            {
                if (risultato.ContainsKey(concetto.Nome))
                    continue;
                foreach (var alias in concetto.Da)
                {
                    var documento = pratica.Documenti.FirstOrDefault(d => d.TipoDocumentoId == alias.DocumentoId);
                    var campo = documento?.Campi.FirstOrDefault(c => c.Nome == alias.Campo && c.Valore is not null);
                    if (campo?.Valore is null)
                        continue;
                    if (ComparatoreValori.ProvaAnalizzaDecimale(campo.Valore) is { } valoreConcetto)
                        risultato[concetto.Nome] = valoreConcetto;
                    break;
                }
            }
        }

        return risultato;
    }

    /// <summary>
    /// I nomi dei campi dichiarati <c>critico</c> nello schema che sono presenti in un solo documento
    /// della pratica — spec §3.3/§4.4. La variabile di contesto <c>campo_critico_senza_corroborazione</c>
    /// è vera quando questa lista non è vuota. Restituita come elenco (non solo un booleano) —
    /// diagnosi ORDINE-LAVORO-demo-registrabile.md P0: un booleano indistinguibile da "fonte unica su
    /// un campo qualunque" produce un messaggio che sembra riferirsi a un'incoerenza mentre in realtà
    /// nomina un campo completamente diverso, magari mai coinvolto nel problema che l'utente osserva.
    /// </summary>
    public static IReadOnlyList<string> CampiCriticiSenzaCorroborazione(PraticaGenerica pratica, DefinizioneFascicolo definizione)
    {
        var nomiCritici = definizione.Documenti.SelectMany(d => d.Campi).Where(c => c.Critico).Select(c => c.Nome).ToHashSet();
        if (nomiCritici.Count == 0)
            return [];

        var valoriPerCampo = ValoriPerCampo(pratica, definizione);
        return nomiCritici
            .Where(nome => valoriPerCampo.TryGetValue(nome, out var valori) && valori.Count == 1)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>Un campo dichiarato <c>obbligatorio</c> mai arrivato popolato nel documento che lo dichiara.</summary>
    public sealed record CampoObbligatorioMancante(string Campo, string DocumentoId, string Gravita);

    /// <summary>
    /// Punto 1, passo B: i campi <c>obbligatorio:
    /// true</c> di un documento realmente presente nella pratica che non sono mai arrivati popolati per
    /// quel documento. Scoping deliberato — solo i documenti DAVVERO presenti (mai lo schema intero):
    /// un documento non caricato non manca "un campo", manca l'intero documento (competenza di
    /// <c>verifica_completezza</c>, un controllo diverso). Prima di questo rilevatore, un campo
    /// obbligatorio mancante non produceva alcun segnale diverso da un campo opzionale mancante — lo
    /// stesso difetto (un requisito dichiarato che nessuno controlla) già corretto più volte in questo
    /// lavoro per fonte-unica/disaccordo/CF letto male.
    /// </summary>
    public static IReadOnlyList<CampoObbligatorioMancante> CampiObbligatoriMancanti(PraticaGenerica pratica, DefinizioneFascicolo definizione)
    {
        var risultato = new List<CampoObbligatorioMancante>();
        foreach (var documentoPratica in pratica.Documenti)
        {
            var documentoDefinito = definizione.Documenti.FirstOrDefault(d => d.Id == documentoPratica.TipoDocumentoId);
            if (documentoDefinito is null)
                continue;

            foreach (var campoDefinito in documentoDefinito.Campi.Where(c => c.Obbligatorio))
            {
                var popolato = documentoPratica.Campi.Any(c => c.Nome == campoDefinito.Nome && c.Valore is not null);
                if (!popolato)
                    risultato.Add(new CampoObbligatorioMancante(campoDefinito.Nome, documentoDefinito.Id, campoDefinito.Gravita));
            }
        }
        return risultato.OrderBy(m => m.DocumentoId, StringComparer.Ordinal).ThenBy(m => m.Campo, StringComparer.Ordinal).ToList();
    }

    private static Valore ValoreDaStringa(string? valore, string? tipo)
    {
        if (valore is null)
            return Valore.Indeterminato;

        return tipo switch
        {
            "decimal" or "int" => ComparatoreValori.ProvaAnalizzaDecimale(valore) is { } d ? Valore.DiDecimale(d) : Valore.Indeterminato,
            "bool" => bool.TryParse(valore, out var b) ? Valore.DiBooleano(b) : Valore.Indeterminato,
            // Punto 1: un campo tipo: date diventava
            // Stringa come ogni altro testo libero — confrontabile solo carattere per carattere, mai
            // sottraibile/ordinabile. ComparatoreValori.ProvaAnalizzaData accetta sia ISO (yyyy-MM-dd)
            // sia italiano (dd/MM/yyyy) — corretto 2026-08-31: prima accettava solo ISO, e un campo
            // realmente riportato in formato italiano da un documento (osservato sul corpus reale,
            // CertificatoStipendioQuotaCedibile.DataAssunzione) diventava silenziosamente Indeterminato
            // se scelto come "primo valore" — stesso principio del Punto 0: un solo posto interpreta
            // "tipo: date", riusato anche dal confronto di disaccordo (RilevaDisaccordi, sotto).
            "date" => ComparatoreValori.ProvaAnalizzaData(valore) is { } data ? Valore.DiData(data) : Valore.Indeterminato,
            _ => Valore.DiStringa(valore),
        };
    }
}
