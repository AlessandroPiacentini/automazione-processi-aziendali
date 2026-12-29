using System.Globalization;

namespace GECO.Omni.Cqs.Core;

/// <summary>
/// Adatta <see cref="QuotaCedibileCalculator"/> (dominio cablato) alla porta generica
/// <see cref="GECO.Omni.Istruttoria.ICalcoloDominio"/> (spec istruttoria-generica-spec.md §3.5), così
/// <c>data/definizioni/cqs.yaml</c> può referenziarlo da <c>calcoli[].riferimento</c> senza che il
/// calcolo di dominio venga riscritto: <see cref="QuotaCedibileCalculator"/> resta l'unica
/// implementazione, cablata e generica condividono lo stesso motore.
/// </summary>
/// <remarks>
/// <see cref="Esegui"/> legge la variante attiva da <c>parametri["variante"]</c> — <c>CalcoloRunner</c>
/// (Istruttoria.Core) la inietta sempre, oltre ai parametri statici di <c>calcoli[].parametri</c> — e la mappa a
/// <see cref="Platea"/>: è l'unico punto che traduce gli id di variante generici (<c>dipendente-privato</c>,
/// <c>dipendente-pubblico</c>, <c>pensionato-inps</c>, gli stessi di <c>cqs.yaml</c>) nell'enum cablato.
/// </remarks>
public sealed class QuotaCedibileCalcoloDominio(IQuotaCedibileCalculator calcolatore) : GECO.Omni.Istruttoria.ICalcoloDominio
{
    /// <inheritdoc />
    public string Id => "quota-cedibile";

    /// <inheritdoc />
    public GECO.Omni.Istruttoria.RisultatoCalcolo Esegui(
        IReadOnlyDictionary<string, decimal?> input, IReadOnlyDictionary<string, object?> parametri)
    {
        // Blocco A (ordine di lavoro CQS, 1 settembre 2026) — IL DIFETTO PIÙ GRAVE trovato stanotte:
        // prima di questa correzione, un NettoMensile assente (mai "?? 0m" da qui in poi) veniva
        // trattato come 0 — QuotaCedibileCalculator con netto 0 produce rataMassima 0, limiteCumulo 0,
        // capacitaResidua negativa, e stampa "Cumulo cessioni/deleghe già al limite del 2/5": una
        // motivazione SICURA E SBAGLIATA nel punto più visibile del prodotto (l'esito finale), che non
        // ha mai avuto niente a che fare col cumulo — era un input mancante travestito da zero. Il
        // calcolo ora si rifiuta esplicitamente di computare quando NettoMensile non è disponibile,
        // invece di calcolare su uno zero implicito — RisultatoCalcolo con Uscite vuoto e un Motivo
        // esplicito, stesso idioma già in uso dal motore 'espressione' per un esito indeterminato (mai
        // zero al posto di indeterminato, P2 `docs/plans/istruttoria-generica-chiusura-limiti.md`).
        // Blocco B (ordine di lavoro CQS, 1 settembre 2026): terzo fallback, NettoMensileLordoCessioni
        // (concetto canonico, comune/documenti.yaml — alimentato anche da EstrattoConto.AccreditoRicorrente).
        // Colma esattamente il buco isolato nel Blocco A: la platea statale non ha mai un campo
        // letteralmente chiamato NettoMensile/NettoMensileCertificato, ma ha sempre un estratto conto.
        // Per privato/pensionato questo fallback non viene mai raggiunto (i primi due risolvono già) —
        // verificato che risolve comunque allo STESSO valore quando raggiunto (AccreditoRicorrente è
        // dimostrato coincidere con NettoMensileCertificato sui dati reali, mai un doppio standard).
        var platea = PlateaDaVariante(parametri.GetValueOrDefault("variante") as string);

        // Blocco 2b (ordine-lavoro-demo-vendibile.md, 2 settembre 2026): quale dei tre risolve non era
        // visibile da nessuna parte — sul caso Cabrini è il terzo (l'accredito ricorrente
        // dell'estratto conto, perché la busta paga statale non riporta il netto), il pezzo di
        // ragionamento più forte che questo calcolo può mostrare a un direttore crediti. Il nome del
        // campo che ha risolto (non un'etichetta italiana) diventa il primo passaggio della catena —
        // stessa convenzione già in uso nel pannello documento (i campi estratti mostrano il nome
        // grezzo, es. "CodiceFiscale") — così il traduttore (App.IstruttoriaDemoWeb) può risalire al
        // documento di provenienza dallo stesso nome, senza che questo adattatore debba conoscere la
        // definizione (riceve solo 'input'/'parametri', mai la DefinizioneFascicolo).
        string nomeCampoNetto;
        decimal? nettoMensile;
        if (input.GetValueOrDefault("NettoMensileCertificato") is { } vNc) { nettoMensile = vNc; nomeCampoNetto = "NettoMensileCertificato"; }
        else if (input.GetValueOrDefault("NettoMensile") is { } vNm) { nettoMensile = vNm; nomeCampoNetto = "NettoMensile"; }
        else if (input.GetValueOrDefault("NettoMensileLordoCessioni") is { } vNl) { nettoMensile = vNl; nomeCampoNetto = "NettoMensileLordoCessioni"; }
        else { nettoMensile = null; nomeCampoNetto = ""; }

        if (nettoMensile is null)
            return new GECO.Omni.Istruttoria.RisultatoCalcolo(
                new Dictionary<string, decimal>(), [],
                "Dato necessario non disponibile: reddito netto mensile. Nessun documento della pratica lo ha fornito (né NettoMensile né NettoMensileCertificato) — il calcolo non procede su un valore assunto pari a zero.");

        // F3.8 (difetto D8, data/definizioni/comune/documenti.yaml + data/definizioni/CLAUDE.md,
        // Decisione 1): BustaPaga.NettoMensile è GIÀ AL NETTO delle cessioni/deleghe in corso —
        // verificato per il dipendente privato SOLO (17 fascicoli reali, Decisione 1). Per
        // pensionato/pubblico, quando questo stesso ramo del fallback risolve
        // (ObisM/ComunicazioneCedibilitaInps.NettoMensile / EstrattoConto.AccreditoRicorrente), il
        // campo è verificato AL LORDO sui dati reali (0,20×netto = QuotaCedibile/CessioniODelegheInCorso
        // attestate, esatto su ogni fascicolo con cessioni già in corso controllato) — nessun
        // aggiustamento lì. Senza questa correzione, un privato SENZA certificato di stipendio
        // (fallback su BustaPaga.NettoMensile) e con una cessione già in corso vedrebbe quella stessa
        // cessione sottratta due volte: una qui (base netta già ridotta), una sotto
        // (QuotaCedibileCalculator.Calcola, CessioniODelegheInCorso) — rata massima e quota residua
        // risulterebbero più basse del dovuto (D8/D-16, docs-prodotto/08-decisioni-e-rischi.md).
        var cessioniPerAggiustamentoNetto = input.GetValueOrDefault("CessioniODelegheInCorso") ?? 0m;
        var nettoAggiustatoPerCessioni = nomeCampoNetto == "NettoMensile" && platea == Platea.DipendentePrivato && cessioniPerAggiustamentoNetto != 0m;
        if (nettoAggiustatoPerCessioni)
            nettoMensile += cessioniPerAggiustamentoNetto;

        // Blocco 2-BIS (ordine-lavoro-demo-vendibile.md, 2 settembre 2026): QuotaCedibileAttestata
        // (Allegato B1 NoiPA, statale) / QuotaCedibile (ObisM/Cedolino pensione/Comunicazione
        // cedibilità, pensionato) erano estratte e usate nei confronti (quadratura-cessioni-quota-residua
        // sul pensionato) ma MAI lette da questo calcolo, che rifaceva sempre e solo netto × 0,20 —
        // ignorando l'attestazione dell'ente, che conosce trattenute che il calcolatore non vede. Non
        // wired per il dipendente privato in questo punto: nessun campo è stato esplicitamente
        // richiesto per quella platea (ordine di lavoro, punto 1) — QuotaCedibileDisponibile
        // (CertificatoStipendioQuotaCedibile) resta fuori perimetro.
        var nomeCampoAttestazione = input.GetValueOrDefault("QuotaCedibileAttestata") is not null ? "QuotaCedibileAttestata"
            : input.GetValueOrDefault("QuotaCedibile") is not null ? "QuotaCedibile"
            : null;
        var attestazione = nomeCampoAttestazione is null ? (decimal?)null : input[nomeCampoAttestazione];

        // Stesso difetto di classe, verificato cercando ogni altro input di questo calcolo che possa
        // arrivare assente: TfrMaturato conta solo per Platea.DipendentePrivato (vedi
        // QuotaCedibileCalculator.Calcola) — un valore assente lì produrrebbe SEMPRE vincoloTfrAttivo
        // (0 - SogliaTfrMinimo è sempre negativo) e un erogabile azzerato per un motivo mai vero (dato
        // mancante spacciato per "TFR insufficiente"). Per le altre platee il campo non è applicabile:
        // un default a 0 lì è innocuo (il ramo che lo userebbe non gira nemmeno), non un bug.
        var tfrMaturatoInput = input.GetValueOrDefault("TfrMaturato");
        if (platea == Platea.DipendentePrivato && tfrMaturatoInput is null)
            return new GECO.Omni.Istruttoria.RisultatoCalcolo(
                new Dictionary<string, decimal>(), [],
                "Dato necessario non disponibile: TFR maturato. Il vincolo TFR si applica al dipendente privato e richiede questo dato — il calcolo non procede assumendolo pari a zero (che azzererebbe sempre l'erogabile per un motivo mai vero).");

        // CessioniODelegheInCorso resta "?? 0m" DELIBERATAMENTE, non per lo stesso disattenzione del
        // bug sopra: il campo è obbligatorio:false su ogni documento che lo dichiara
        // (data/definizioni/comune/documenti.yaml) proprio perché una persona senza cessioni/deleghe
        // in corso è un caso reale e comune, non un buco di estrazione — a differenza di NettoMensile
        // (sempre obbligatorio:true da qualche documento) e TfrMaturato (stesso principio per il
        // privato), qui "assente" e "zero" sono la stessa cosa per costruzione dello schema.
        // F3.7 (07-roadmap-work-package.md): durata_mesi e tasso_annuo_nominale, IN ORDINE, dal SECCI
        // (DurataMesi preferito, NumeroRate come segnale equivalente — un piano di ammortamento
        // mensile ha lo stesso numero di mesi e di rate) — mai un riferimento diretto a
        // "Secci"/"ContrattoPianoAmmortamento" qui: questo adattatore riceve solo 'input'/'parametri'
        // consolidati, con la stessa chiave qualunque sia il documento di provenienza (i due
        // condividono lo stesso blocco campi, comune/documenti.yaml, &amp;campi-finanziamento). In
        // mancanza, i parametri statici della definizione (cqs.yaml, calcoli[0].parametri) — con un
        // passaggio che lo dichiara esplicitamente, mai un fallback silenzioso (stesso principio del
        // Blocco A sopra per NettoMensile).
        string nomeCampoDurata;
        int durataMesi;
        if (input.GetValueOrDefault("DurataMesi") is { } vDm) { durataMesi = (int)vDm; nomeCampoDurata = "DurataMesi"; }
        else if (input.GetValueOrDefault("NumeroRate") is { } vNr) { durataMesi = (int)vNr; nomeCampoDurata = "NumeroRate"; }
        else { durataMesi = ConvertiInt(parametri.GetValueOrDefault("durata_mesi"), 120); nomeCampoDurata = ""; }

        // Tan sul SECCI è una PERCENTUALE (es. 8.69 = 8,69%) — il calcolatore vuole una frazione
        // decimale (0.0869), stessa unità di parametri["tasso_annuo_nominale"] (0.08 = 8%, cqs.yaml).
        string nomeCampoTasso;
        decimal tassoAnnuoNominale;
        if (input.GetValueOrDefault("Tan") is { } vTan) { tassoAnnuoNominale = vTan / 100m; nomeCampoTasso = "Tan"; }
        else { tassoAnnuoNominale = ConvertiDecimal(parametri.GetValueOrDefault("tasso_annuo_nominale"), 0.08m); nomeCampoTasso = ""; }

        var request = new QuotaCedibileRequest(
            NettoMensile: nettoMensile.Value,
            DurataMesi: durataMesi,
            TassoAnnuoNominale: tassoAnnuoNominale,
            TfrMaturato: tfrMaturatoInput ?? 0m,
            CessioniODelegheInCorso: input.GetValueOrDefault("CessioniODelegheInCorso") ?? 0m,
            Platea: platea);

        // Punto Policy Cliente, Tappa B gruppi 1-2:
        // LimiteCumuloRelativo/SogliaTfrMinimo/QuotaMinimaVitalePensionato sono valori di POLICY,
        // risolti da DefinizioneLoader (RisolviCalcoli, V38/V39) dentro 'parametri' quando cqs.yaml li
        // dichiara via 'calcoli[].parametri_policy' — lo stesso canale già usato da durata_mesi/
        // tasso_annuo_nominale. Assenti da 'parametri' (nessuna policy dichiarata per quel calcolo, o un
        // chiamante che non passa da questo meccanismo) -> il default di QuotaCedibileOptions, IDENTICO
        // al vecchio comportamento cablato (mai un valore diverso in silenzio): il calcolatore iniettato
        // via costruttore resta il percorso quando nessuna delle tre chiavi è presente, la costruzione
        // locale sotto quando almeno una lo è — cosí il binding è verificabile (cambiare il valore nella
        // policy cambia davvero il risultato) invece di essere una lettura che non scatta mai.
        var haParametriPolicy = parametri.ContainsKey("limite_cumulo_relativo")
            || parametri.ContainsKey("soglia_tfr_minimo") || parametri.ContainsKey("quota_minima_vitale_pensionato");

        var calcolatoreEffettivo = calcolatore;
        if (haParametriPolicy)
        {
            var predefiniti = new QuotaCedibileOptions();
            calcolatoreEffettivo = new QuotaCedibileCalculator(new QuotaCedibileOptions
            {
                LimiteCumuloRelativo = ConvertiDecimal(parametri.GetValueOrDefault("limite_cumulo_relativo"), predefiniti.LimiteCumuloRelativo),
                SogliaTfrMinimo = ConvertiDecimal(parametri.GetValueOrDefault("soglia_tfr_minimo"), predefiniti.SogliaTfrMinimo),
                QuotaMinimaVitalePensionato = ConvertiDecimal(parametri.GetValueOrDefault("quota_minima_vitale_pensionato"), predefiniti.QuotaMinimaVitalePensionato),
            });
        }

        var risultato = calcolatoreEffettivo.Calcola(request);

        var uscite = new Dictionary<string, decimal>
        {
            ["RataMassima"] = risultato.RataMassima,
            ["ImportoErogabileStimato"] = risultato.ImportoErogabileStimato,
            ["QuotaGiaImpegnata"] = risultato.QuotaGiaImpegnata,
            ["QuotaResidua"] = risultato.QuotaResidua,
            ["VincoloTfrAttivo"] = risultato.VincoloTfrAttivo ? 1m : 0m,
        };

        // Blocco 2b: i dati in ingresso al calcolo diventano i primi passaggi della catena, prima di
        // quelli calcolati da QuotaCedibileCalculator — 'Nome' è il nome grezzo del campo (mai
        // un'etichetta italiana), cosicché LiveTranslatorGenerico possa risalire al documento di
        // provenienza dallo stesso identificatore usato da ConsolidamentoPratica.ValoriPerCampo. Solo i
        // dati che sono davvero arrivati da un documento (mai un valore di fallback silenzioso, es.
        // CessioniODelegheInCorso assente = nessuna cessione, non un dato mancante travestito).
        var passaggiInput = new List<GECO.Omni.Istruttoria.PassaggioCalcolo>();
        if (nettoAggiustatoPerCessioni)
        {
            // F3.8/D8: il valore grezzo del documento (già netto di cessioni) resta visibile per
            // primo, poi l'aggiustamento esplicito — mai una somma nascosta dentro un unico numero
            // senza dire da dove viene.
            passaggiInput.Add(new(nomeCampoNetto, "Netto in busta paga — GIÀ AL NETTO delle cessioni/deleghe già in corso (dato in ingresso, non calcolato).", nettoMensile.Value - cessioniPerAggiustamentoNetto));
            passaggiInput.Add(new("Base di calcolo (netto in busta + cessioni già in corso)",
                "Nessun certificato di stipendio in questa pratica: il quinto teorico (20%/40% di legge) si calcola sul netto AL LORDO delle cessioni/deleghe già in corso, non sul netto già decurtato che il dipendente vede in busta — sommate qui esplicitamente, per non sottrarre la stessa cessione una seconda volta più sotto.",
                nettoMensile.Value));
        }
        else
        {
            passaggiInput.Add(new(nomeCampoNetto, "Reddito netto mensile usato dal calcolo — dato in ingresso, non calcolato.", nettoMensile.Value));
        }
        if (platea == Platea.DipendentePrivato)
            passaggiInput.Add(new("TfrMaturato", "TFR maturato — dato in ingresso, non calcolato.", tfrMaturatoInput!.Value));
        // F3.7: durata/tasso, sempre mostrati — dal SECCI quando disponibile, dal parametro di
        // definizione quando no (dichiarato esplicitamente, mai un fallback silenzioso).
        passaggiInput.Add(nomeCampoDurata != ""
            ? new(nomeCampoDurata, "Durata del piano di rimborso in mesi — dato in ingresso dal SECCI/contratto, non calcolato.", durataMesi)
            : new("Durata (parametro di definizione)", $"Nessun SECCI/contratto con piano di ammortamento disponibile in questa pratica: durata presa dal parametro di definizione ({durataMesi} mesi, cqs.yaml) — dichiarato esplicitamente, non un dato del fascicolo.", durataMesi));
        passaggiInput.Add(nomeCampoTasso != ""
            ? new(nomeCampoTasso, "TAN (tasso annuo nominale) — dato in ingresso dal SECCI, non calcolato.", tassoAnnuoNominale)
            : new("Tasso (parametro di definizione)", $"Nessun SECCI disponibile in questa pratica: tasso annuo nominale preso dal parametro di definizione ({tassoAnnuoNominale:P0}, cqs.yaml) — dichiarato esplicitamente, non un dato del fascicolo.", tassoAnnuoNominale));

        var cessioniODelegheInput = input.GetValueOrDefault("CessioniODelegheInCorso");
        if (cessioniODelegheInput is { } vCod)
            passaggiInput.Add(new("CessioniODelegheInCorso",
                // Doppio quinto — cessione+delega (ordine-lavoro-demo-vendibile.md, Blocco 2-BIS):
                // questo totale aggrega cessione e delega senza distinguerle — nessun documento di
                // questo prodotto (comune/documenti.yaml) riporta la composizione separata dei due
                // istituti (la cessione è opponibile al datore, la delega è volontaria e revocabile).
                // Dichiarato esplicitamente invece di far finta che il dato sia più preciso di quanto è.
                "Cessioni e deleghe già in corso — dato in ingresso, non calcolato. Il totale aggrega cessione e delega senza distinguerle: nessun documento di questa pratica ne riporta la composizione separata.",
                vCod));

        // Blocco 2-BIS, punto 2/3/4: l'attestazione, quando c'è, apre la catena (è la fonte
        // autorevole per un revisore) — il quinto teorico resta comunque calcolato sotto, mai
        // sostituito in silenzio (Cabrini: attestazione 0,00, quinto teorico 318,20 — sostituire
        // avrebbe prodotto un falso rifiuto). Quando manca, lo si dice a chiusura, col valore teorico
        // già calcolato (mai un numero fabbricato per rappresentare un'assenza — PassaggioCalcolo.Valore
        // resta un decimal reale anche qui).
        var passaggiAttestazione = new List<GECO.Omni.Istruttoria.PassaggioCalcolo>();
        if (attestazione is not null)
        {
            passaggiAttestazione.Add(new(nomeCampoAttestazione!,
                "Quota massima cedibile attestata dall'amministrazione/ente — fonte autorevole (conosce trattenute che questo calcolo non vede). Il calcolo prosegue comunque sul quinto teorico del netto, mostrato di seguito: un'attestazione più bassa (anche zero) è una divergenza da verificare, non sostituisce il calcolo in silenzio.",
                attestazione.Value));
        }

        var passaggiChiusura = new List<GECO.Omni.Istruttoria.PassaggioCalcolo>();
        if (attestazione is null)
        {
            passaggiChiusura.Add(new("Quinto teorico (nessuna attestazione)",
                "Nessuna attestazione dell'ente/amministrazione disponibile in questa pratica: il valore usato è il quinto teorico calcolato dal solo netto mensile — da confermare col certificato/comunicazione di quota cedibile quando disponibile.",
                risultato.RataMassima));
        }
        // Doppio quinto, non applicabilità per platea (ordine-lavoro-demo-vendibile.md, Blocco 2-BIS):
        // la delega di pagamento segue lo schema civilistico della delegazione (artt. 1268-1269 c.c.),
        // non il DPR 180/1950 — gli enti pensionistici non prestano l'accettazione volontaria che
        // richiede (stessa fonte di data/definizioni/prodotti/delega-pagamento.yaml). Un pensionato può
        // avere più cessioni cumulate, mai una delega: mostrato solo quando la domanda si pone davvero
        // (cessioni/deleghe già in corso presenti), non su ogni pratica pensionato.
        if (platea == Platea.PensionatoInps && cessioniODelegheInput is > 0m)
        {
            passaggiChiusura.Add(new("Delega di pagamento (secondo quinto)",
                "Non applicabile a questa platea: la delega di pagamento richiede l'accettazione volontaria del datore di lavoro (artt. 1268-1269 c.c.), che un ente pensionistico non presta. L'importo di cessioni/deleghe già in corso qui sopra, per un pensionato, può rappresentare solo cessioni cumulate — mai una delega.",
                0m));
        }

        var passaggi = passaggiAttestazione
            .Concat(passaggiInput)
            .Concat(risultato.Passaggi.Select(p => new GECO.Omni.Istruttoria.PassaggioCalcolo(p.Nome, p.Descrizione, p.Valore)))
            .Concat(passaggiChiusura)
            .ToList();

        var motivo = risultato.Motivazioni.Count == 0 ? null : string.Join(" ", risultato.Motivazioni);

        return new GECO.Omni.Istruttoria.RisultatoCalcolo(uscite, passaggi, motivo);
    }

    private static Platea PlateaDaVariante(string? variante) => variante switch
    {
        "dipendente-privato" => Platea.DipendentePrivato,
        "dipendente-pubblico" => Platea.DipendentePubblicoNoiPA,
        "pensionato-inps" => Platea.PensionatoInps,
        _ => throw new CqsDomainException($"Variante '{variante}' sconosciuta per il calcolo della quota cedibile."),
    };

    private static int ConvertiInt(object? valore, int predefinito) =>
        valore is null ? predefinito : Convert.ToInt32(valore, CultureInfo.InvariantCulture);

    private static decimal ConvertiDecimal(object? valore, decimal predefinito) =>
        valore is null ? predefinito : Convert.ToDecimal(valore, CultureInfo.InvariantCulture);
}
