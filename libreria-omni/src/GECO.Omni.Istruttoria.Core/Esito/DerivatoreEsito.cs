using System.Globalization;

namespace GECO.Omni.Istruttoria.Core.Esito;

/// <summary>
/// F2.4 (22/09): deriva l'<see cref="EsitoIstruttoria"/> da uno <see cref="StatoIstruttoria"/> — porto
/// letterale di <c>LiveTranslatorGenerico.DerivaEsitoBase</c>/<c>DerivaEsito</c> (App.IstruttoriaDemoWeb),
/// funzione pura ora condivisa (le regole di 04-architettura-prodotto.md §4: ordine di priorità dei
/// problemi, titoli per famiglia, "esito uno, cause tutte", Segnalazioni/Informazioni sempre presenti
/// accanto all'esito). Stesso identico ordine, stesso testo — nessuna riscrittura, solo lo spostamento
/// da campi privati di un traduttore SSE a un parametro esplicito.
/// </summary>
public static class DerivatoreEsito
{
    /// <summary>Un problema deterministico trovato, in ordine di priorità — la stessa forma di <see cref="CausaBloccante"/>, un livello più in alto.</summary>
    private sealed record ProblemaBase(ClasseEsito Cls, string Title, string Reason, IReadOnlyList<EvidenzaEsito> Evidence);

    /// <summary>
    /// D1.3: <c>Cls</c>/<c>Title</c>/<c>Reason</c>/<c>Evidence</c> derivano **solo** dai controlli
    /// deterministici (<see cref="DerivaEsitoBase"/>) — mai il giudice AI. <c>Segnalazioni</c>/
    /// <c>Informazioni</c> sono liste separate, sempre allegate qualunque sia l'esito: un campo a fonte
    /// unica o un rilievo di plausibilità del giudice non cambiano mai <c>Cls</c>, ma un umano li vede
    /// comunque.
    /// </summary>
    public static EsitoIstruttoria Deriva(StatoIstruttoria stato)
    {
        var (cls, title, reason, evidence) = DerivaEsitoBase(stato);

        // Punto 3: i confronti attenzione/informativa confluiscono negli stessi due canali del giudice
        // (D1.3) — un solo schema a tre canali per tutto il prodotto, non due modelli di gravità diversi
        // per due fonti diverse.
        var segnalazioni = new List<EvidenzaEsito>(stato.SegnalazioniGiudice);
        segnalazioni.AddRange(stato.SegnalazioniConfronti);
        segnalazioni.AddRange(stato.SegnalazioniValidatori);
        segnalazioni.AddRange(stato.SegnalazioniCampiObbligatori);

        var informazioni = new List<EvidenzaEsito>(stato.InformazioniGiudice);
        if (stato.FonteUnica)
            informazioni.AddRange(stato.CampiFonteUnica.Select(campo => new EvidenzaEsito("Campo senza corroborazione", campo)));
        informazioni.AddRange(stato.DisaccordiInformativi);
        informazioni.AddRange(stato.InformazioniConfronti);
        informazioni.AddRange(stato.InformazioniValidatori);
        informazioni.AddRange(stato.InformazioniCampiObbligatori);
        // ADR-15 (F3.9): un controllo esterno dichiarato attivo ma senza un provider configurato in
        // questo deployment (screening AML/PEP) è "non_eseguito", riportato fra le informazioni — mai
        // taciuto, mai spacciato per superato.
        if (stato.InformazioniAml is not null)
            informazioni.AddRange(stato.InformazioniAml);

        return new EsitoIstruttoria(cls, title, reason, evidence, segnalazioni, informazioni);
    }

    /// <summary>
    /// Priorità della diagnosi — stesso ordine dei nodi della pipeline generica: il primo problema
    /// deterministico reale trovato decide <c>Cls</c>/<c>Title</c> ("esito uno"), ma il motivo elenca
    /// SEMPRE ogni altro problema indipendente già trovato ("cause tutte"). Prima di questa correzione
    /// (31 agosto 2026, portata qui invariata), una pratica con più di un problema simultaneo (es. uno
    /// screening PEP che blocca E una verifica di completezza già conclusa incompleta) mostrava solo il
    /// primo in ordine di priorità — il costo di un giro in più per il cliente, quello che il prodotto
    /// vende di togliere. Il ramo AML scatta solo se <see cref="StatoIstruttoria.AmlMatch"/> non è
    /// <c>null</c> (la definizione l'ha reso disponibile) — coerente con "capacità omessa non emette
    /// eventi" (spec §4.4). Il giudice AI non ha un ramo qui (D1.3): un rilievo del giudice non decide
    /// mai <c>Cls</c>, solo Segnalazioni/Informazioni.
    /// </summary>
    private static (ClasseEsito Cls, string Title, string Reason, IReadOnlyList<EvidenzaEsito> Evidence) DerivaEsitoBase(StatoIstruttoria stato)
    {
        var problemi = new List<ProblemaBase>();

        if (stato.Illeggibile)
            problemi.Add(new(ClasseEsito.Ambra, "Ricarica richiesta — qualità insufficiente",
                $"Il documento arriva in una qualità insufficiente per una lettura affidabile. Invece di estrarre numeri inaffidabili e fidarsene, il gate qualità lo respinge e chiede di ricaricarlo: {stato.IlleggibileDettaglio}",
                [new EvidenzaEsito("Azione", "Richiesta ricarica")]));

        if (stato.FormatoNonValido)
            problemi.Add(new(ClasseEsito.Rosso, "Bloccato — formato campo non valido",
                $"Un campo critico non supera la validazione di formato (checksum): {stato.FormatoNonValidoDettaglio}",
                [new EvidenzaEsito("Controllo", "Checksum")]));

        if (stato.ConfrontoBloccante)
        {
            // Punto 3: "disaccordo tra documenti" era il titolo generico riusato per QUALUNQUE confronto
            // bloccante — trovato dal vivo su documento-identita-scaduto, che non confronta affatto due
            // documenti. Il titolo dipende dalla famiglia (quale storia raccontare), e dice quante cause
            // ci sono quando sono più di una — l'esito resta uno solo, ma un revisore che legge solo il
            // titolo non ne perde nessuna.
            var famiglie = stato.CauseBloccanti.Select(c => c.Famiglia).Distinct().ToList();
            var famigliaDominante = famiglie.Count == 1 ? famiglie[0] : FamigliaConfrontoValori.Disaccordo;
            var (titoloSingolo, descrizione) = TitoloEDescrizionePerFamiglia(famigliaDominante);

            var title = stato.CauseBloccanti.Count <= 1
                ? titoloSingolo
                : $"Bloccato — {stato.CauseBloccanti.Count} cause" + (famiglie.Count == 1 ? $" ({EtichettaFamiglia(famiglie[0])})" : "");

            // Il dettaglio della violazione non va ripetuto qui quando c'è una sola causa — è già
            // nell'Evidence sotto (stesso testo, due volte di seguito nel pannello altrimenti). Con più
            // cause, elencarle nel motivo è l'unico modo per cui il titolo/motivo (letto per primo) non
            // ne nasconda nessuna.
            var reason = stato.CauseBloccanti.Count > 1
                ? $"{descrizione} {stato.CauseBloccanti.Count} controlli indipendenti sono in violazione, non solo il primo: {string.Join("; ", stato.CauseBloccanti.Select(c => c.Nome))}."
                : descrizione;

            problemi.Add(new(ClasseEsito.Rosso, title, reason,
                stato.ConfrontoEvidenza.Count > 0 ? stato.ConfrontoEvidenza : [new EvidenzaEsito("Riscontro", "Disaccordo cross-documento")]));
        }

        // Un controllo dichiarato attivo che non ha mai risposto (giudice AI mai risolto, calcoli mai
        // nemmeno avviati...) non deve mai lasciare che l'esito scivoli fino a "Fonte unica" o al verde
        // come se nulla fosse successo — va segnalato prima di qualunque esito che presuma che tutti i
        // controlli abbiano davvero girato.
        if (stato.NodiNonRisolti.Count > 0)
            problemi.Add(new(ClasseEsito.Rosso, "Errore — controllo non concluso",
                $"{string.Join(", ", stato.NodiNonRisolti)}: dichiarato attivo per questa pratica, ma non ha restituito un esito in questa esecuzione. Il motore non genera una proposta finché ogni controllo attivo non risponde — mai un esito silenzioso.",
                stato.NodiNonRisolti.Select(n => new EvidenzaEsito("Controllo mai concluso", n)).ToList()));

        if (stato.AmlMatch == true)
            problemi.Add(new(ClasseEsito.Ambra, "Verifica rafforzata — persona politicamente esposta",
                $"Lo screening antiriciclaggio trova una corrispondenza con la lista di screening (livello {stato.AmlLivello}). Il motore non blocca la persona, ma impone le misure rafforzate e sospende per l'approvazione umana. {stato.AmlMotivo}",
                [new EvidenzaEsito("Screening AML", "match"), new EvidenzaEsito("Livello", stato.AmlLivello ?? "n/d"), new EvidenzaEsito("Misure", "Rafforzate")]));

        if (stato.Completa == false)
            problemi.Add(new(ClasseEsito.Ambra, "Incompleto — richiesta di integrazione generata",
                $"Mancano documenti obbligatori per questa variante: {string.Join(", ", stato.Mancanti)}. Il motore non prova a \"tirare avanti\": segnala i documenti mancanti, prepara la richiesta di integrazione al cliente e sospende.",
                [new EvidenzaEsito("Mancanti", string.Join(", ", stato.Mancanti)), new EvidenzaEsito("Azione", "Richiesta integrazione"), new EvidenzaEsito("Stato", "Sospeso")]));

        if (stato.CalcoloMotivo is not null)
            problemi.Add(new(ClasseEsito.Rosso, "Non idoneo — esito del calcolo sfavorevole", stato.CalcoloMotivo,
                (stato.CalcoloUscite ?? new Dictionary<string, decimal>())
                    .Select(kv => new EvidenzaEsito(kv.Key, kv.Value.ToString("0.00", CultureInfo.InvariantCulture))).ToList()));

        if (problemi.Count > 0)
        {
            var principale = problemi[0];
            if (problemi.Count == 1)
                return (principale.Cls, principale.Title, principale.Reason, principale.Evidence);

            // "Esito uno, cause tutte": Cls/Title restano quelli del primo problema in ordine di
            // priorità — mescolare severità diverse (amber+red) in un titolo unico avrebbe mentito sulla
            // gravità reale. Il motivo, letto subito dopo il titolo, nomina ogni altro problema
            // indipendente già trovato: un fascicolo PEP e incompleto non nasconde più l'incompletezza
            // dietro lo screening — un solo giro, non due.
            var altri = problemi.Skip(1).Select(p => p.Title).ToList();
            var reason = $"{principale.Reason} Attenzione: rilevati anche altri {altri.Count} problemi indipendenti, non solo questo — {string.Join("; ", altri)}.";
            return (principale.Cls, principale.Title, reason, principale.Evidence);
        }

        // D1.3: fonte-unica non è più un esito a sé — è una circostanza sul fascicolo, non un difetto
        // (un campo critico con una sola fonte può benissimo essere corretto). Confluisce sempre in
        // Informazioni (vedi Deriva), qualunque sia Cls qui.

        if (!stato.FascicoloGenerato)
            return (ClasseEsito.Ambra, "Istruttoria non conclusa in questa esecuzione",
                string.IsNullOrWhiteSpace(stato.TestoFinaleAgente)
                    ? "L'agente si è fermato prima di completare tutti i controlli, senza un motivo di blocco tracciato. Riprova: con un input identico l'esito può variare da run a run."
                    : stato.TestoFinaleAgente!,
                [new EvidenzaEsito("Fascicolo generato", "no")]);

        var evidenzaPulito = (stato.CalcoloUscite ?? new Dictionary<string, decimal>())
            .Select(kv => new EvidenzaEsito(kv.Key, kv.Value.ToString("0.00", CultureInfo.InvariantCulture))).ToList();

        return (ClasseEsito.Verde, "Proposta di delibera — in attesa di firma",
            "Documenti completi e coerenti, calcolo di dominio favorevole, nessun segnale di rischio bloccante rilevato dai controlli disponibili. Il motore prepara la proposta e la passa all'istruttore per la firma.",
            evidenzaPulito);
    }

    /// <summary>
    /// Titolo e frase narrativa per famiglia di confronto bloccante — "disaccordo tra documenti" era il
    /// testo generico riusato per qualunque violazione, anche una scadenza (che non confronta affatto due
    /// documenti) o una quadratura (un'identità aritmetica interna, non un disaccordo). Il default
    /// (qualunque famiglia non elencata qui) resta il testo originale — comportamento invariato per ogni
    /// confronto che non ha dichiarato una famiglia diversa da "disaccordo".
    /// </summary>
    private static (string Title, string Descrizione) TitoloEDescrizionePerFamiglia(string famiglia) => famiglia switch
    {
        FamigliaConfrontoValori.Quadratura => ("Bloccato — quadratura non torna",
            "Un calcolo interno alla pratica non torna: due valori che dovrebbero coincidere per costruzione (es. lordo annuo e lordo mensile per le mensilità, o TFR maturato e anzianità di servizio) non coincidono. Il riscontro deterministico lo intercetta e lo porta in revisione."),
        FamigliaConfrontoValori.Scadenza => ("Bloccato — documento scaduto",
            "Un documento della pratica risulta scaduto, o datato dopo la data di istruttoria. Un documento non più valido non può sostenere una decisione — il controllo lo intercetta e lo porta in revisione."),
        FamigliaConfrontoValori.Presenza => ("Bloccato — documento richiesto mancante",
            "Un documento richiesto da un confronto della pratica non risulta presente."),
        FamigliaConfrontoValori.CampoMancante => ("Bloccato — campo obbligatorio mancante",
            "Un campo dichiarato obbligatorio non è mai arrivato popolato in nessun documento della pratica che lo prevede. Il documento è presente, ma quel dato non è mai stato letto — non è un'ipotesi, è un requisito dichiarato dallo schema del prodotto."),
        _ => ("Bloccato — disaccordo tra documenti",
            "Lo stesso dato vale in modo diverso su due documenti della pratica. È il tipo di svista che un occhio stanco firmerebbe. Il riscontro cross-documento la intercetta e la porta in revisione."),
    };

    private static string EtichettaFamiglia(string famiglia) => famiglia switch
    {
        FamigliaConfrontoValori.Quadratura => "quadratura",
        FamigliaConfrontoValori.Scadenza => "scadenza",
        FamigliaConfrontoValori.Presenza => "documento mancante",
        FamigliaConfrontoValori.CampoMancante => "campo mancante",
        _ => "disaccordo",
    };
}
