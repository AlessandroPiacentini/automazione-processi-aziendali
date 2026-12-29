namespace GECO.Omni.Cqs.Core;

/// <summary>
/// Implementazione deterministica del calcolo della quota cedibile (§4 del documento sorgente):
/// rata massima (1/5 del netto — <b>tetto di legge</b>, art. 5 DPR 180/1950), importo erogabile
/// stimato (valore attuale della rendita), vincolo TFR (solo <see cref="Platea.DipendentePrivato"/>)
/// e quota minima vitale (solo <see cref="Platea.PensionatoInps"/>). Nessuna chiamata LLM.
///
/// <para>
/// Cumulo con cessioni/deleghe in corso: per <see cref="Platea.DipendentePrivato"/>/
/// <see cref="Platea.DipendentePubblicoNoiPA"/> è <see cref="QuotaCedibileOptions.LimiteCumuloRelativo"/>
/// (40% di default — <b>PRASSI, non legge</b>: l'art. 70 consente fino al 50% col consenso esplicito
/// dell'amministrazione/datore, vedi il commento su quella proprietà per la fonte), perché per queste
/// platee cessione e delega sono due istituti distinti che possono cumularsi. Per
/// <see cref="Platea.PensionatoInps"/> il limite cumulativo è invece un <b>vincolo di dominio</b>, mai
/// configurabile: coincide col tetto della singola cessione (un quinto) — la delega di pagamento non
/// è ammessa per questa platea (l'ente pensionistico non presta l'accettazione volontaria che
/// richiede), e una seconda cessione richiede l'estinzione della prima, non un cumulo con essa.
/// Verificato costruendo un caso reale prima di correggere (2 settembre 2026): senza questa
/// distinzione il calcolo concedeva un secondo quinto pieno a un pensionato con una cessione già in
/// corso al quinto pieno — confermato anche sul corpus reale (ground truth, 02-quota-satura/
/// 03-quota-vitale) e su 289-pensionato-doppio-quinto-aporti.
/// </para>
/// </summary>
public sealed class QuotaCedibileCalculator(QuotaCedibileOptions? options = null) : IQuotaCedibileCalculator
{
    private readonly QuotaCedibileOptions _options = options ?? new QuotaCedibileOptions();

    /// <inheritdoc/>
    public QuotaCedibileResult Calcola(QuotaCedibileRequest request)
    {
        if (request.DurataMesi is <= 0 or > 120)
            throw new CqsDomainException(
                $"La durata del piano deve essere compresa tra 1 e 120 mesi (richiesti: {request.DurataMesi}).");

        var passaggi = new List<PassaggioCalcolo>();
        var motivazioni = new List<string>();

        var rataMassima = Math.Round(request.NettoMensile * 0.20m, 2);
        passaggi.Add(new PassaggioCalcolo(
            "Rata massima (1/5 del netto)",
            "Il 20% del netto mensile è il tetto di legge per una nuova cessione (DPR 180/1950).",
            rataMassima));

        // Ordine di lavoro (2 settembre 2026) — verificato prima di correggere, non assunto: costruito
        // un caso (netto 1.000, cessione già in corso a un quinto pieno, pensionato-inps) e osservato
        // che con limite_cumulo_relativo 0,40 (di default, pensato per privato/pubblico che possono
        // cumulare cessione+delega) il calcolo concedeva RataMassima=200,00 e QuotaResidua=200,00 — un
        // secondo quinto pieno a un pensionato. Per l'INPS non esiste: la delega di pagamento segue lo
        // schema civilistico della delegazione (artt. 1268-1269 c.c.), che un ente pensionistico non
        // presta, e una seconda cessione richiede l'estinzione della prima (da qui il documento
        // 'conteggio-estintivo' in checklist), non si cumula con essa come farebbe una delega. Per
        // questa platea il tetto cumulativo è quindi di DOMINIO, non di prassi/policy: coincide col
        // tetto della singola cessione (un quinto), mai configurabile via LimiteCumuloRelativo — stesso
        // trattamento già riservato a "documento scaduto" (vincolo di dominio, non di policy cliente).
        // Verificato sul corpus reale (ground truth, 5 fascicoli pensionato con cessioni già in corso):
        // 81-vattimo/85-iacovelli/89-righi (02-quota-satura) risultavano — sotto la regola precedente —
        // erroneamente quasi non saturi (quotaResidua ~= un secondo quinto quasi pieno), in contraddizione
        // col proprio nome e con l'esito "calcolo-sfavorevole" già dichiarato in esiti-attesi.json.
        var pensionatoInps = request.Platea == Platea.PensionatoInps;
        var limiteCumulo = pensionatoInps
            ? rataMassima
            : Math.Round(request.NettoMensile * _options.LimiteCumuloRelativo, 2);
        var capacitaResidua = limiteCumulo - request.CessioniODelegheInCorso;
        passaggi.Add(pensionatoInps
            ? new PassaggioCalcolo(
                "Capacità residua sotto il limite di cumulo (pensionato INPS — vincolo di dominio, non prassi)",
                "Per un pensionato INPS il limite cumulativo coincide col tetto della singola cessione (un quinto, art. 5 DPR 180/1950): la delega di pagamento non è ammessa per questa platea, e una seconda cessione richiede l'estinzione della prima, non si cumula con essa — meno quanto già impegnato.",
                Math.Round(capacitaResidua, 2))
            : new PassaggioCalcolo(
                "Capacità residua sotto il limite di cumulo (prassi, non legge)",
                $"Limite cumulativo di cessioni e deleghe ({_options.LimiteCumuloRelativo:P0} del netto, prassi dell'istituto — non l'art. 5 DPR 180/1950 che fissa il 20% della singola cessione) meno quanto già impegnato.",
                Math.Round(capacitaResidua, 2)));

        if (capacitaResidua <= 0m)
            motivazioni.Add(pensionatoInps
                ? "Cessione già in corso al tetto della singola cessione (un quinto, vincolo di dominio per il pensionato INPS — la delega non è ammessa): nessuna quota residua disponibile senza estinguere la cessione in corso."
                : $"Cumulo cessioni/deleghe in corso già al limite di cumulo dell'istituto ({_options.LimiteCumuloRelativo:P0} del netto, prassi): nessuna quota residua disponibile per una nuova cessione.");

        var quotaResidua = Math.Round(Math.Max(0m, Math.Min(rataMassima, capacitaResidua)), 2);
        passaggi.Add(new PassaggioCalcolo(
            "Quota residua disponibile",
            "Il minore tra la rata massima e la capacità residua sotto il cumulo.",
            quotaResidua));

        var tassoMensile = request.TassoAnnuoNominale / 12m;
        var importoErogabile = Math.Round(ValoreAttualeRendita(quotaResidua, tassoMensile, request.DurataMesi), 2);
        passaggi.Add(new PassaggioCalcolo(
            "Importo erogabile stimato (ante vincoli aggiuntivi)",
            $"Valore attuale della rendita di {quotaResidua:0.00} € per {request.DurataMesi} mesi al tasso mensile derivato dal {request.TassoAnnuoNominale:P2} annuo.",
            importoErogabile));

        var vincoloTfrAttivo = false;
        decimal? tfrMinimoResiduo = null;

        if (request.Platea == Platea.DipendentePrivato)
        {
            tfrMinimoResiduo = Math.Round(request.TfrMaturato - _options.SogliaTfrMinimo, 2);
            if (tfrMinimoResiduo < 0m)
            {
                vincoloTfrAttivo = true;
                var fattore = _options.SogliaTfrMinimo <= 0m
                    ? 1m
                    : Math.Clamp(request.TfrMaturato / _options.SogliaTfrMinimo, 0m, 1m);
                importoErogabile = Math.Round(importoErogabile * fattore, 2);
                passaggi.Add(new PassaggioCalcolo(
                    "Taglio per vincolo TFR",
                    $"TFR maturato ({request.TfrMaturato:0.00} €) sotto la soglia minima di copertura ({_options.SogliaTfrMinimo:0.00} €): erogabile ridotto proporzionalmente.",
                    importoErogabile));
                motivazioni.Add(
                    $"TFR maturato insufficiente rispetto alla soglia minima di copertura ({_options.SogliaTfrMinimo:0.00} €): erogabile ridotto.");
            }
        }

        if (request.Platea == Platea.PensionatoInps)
        {
            // Ordine di lavoro (3 settembre 2026) — verificato sui documenti reali, non sul nome del
            // campo: NettoMensile su OBIS/M è la pensione netta d'imposta ("effettivamente erogata"),
            // ma NON è già al netto di una cessione/delega GIÀ in corso — identità aritmetica
            // NettoMensile = ImportoLordoMensile − RitenuteIrpef, verificata esatta su 3 fascicoli reali
            // (290-tomasini, 306-gianinazzi, 01-mezzetta), che ignora CessioniODelegheInCorso anche
            // quando quest'ultima è > 0 (290-tomasini: 57,63 già trattenuti, mai sottratti). Il residuo
            // realmente disponibile al pensionato, prima di QUALSIASI nuova rata, è quindi
            // NettoMensile − CessioniODelegheInCorso — non NettoMensile da solo. Senza questa
            // sottrazione il taglio per quota minima vitale confrontava contro un netto più alto di
            // quello davvero in tasca, sottostimando il taglio necessario (o, come su 290-tomasini dopo
            // il fix del cumulo di dominio sopra, non scattando affatto quando invece doveva).
            var nettoResiduoDopoRata = request.NettoMensile - request.CessioniODelegheInCorso - quotaResidua;
            if (nettoResiduoDopoRata < _options.QuotaMinimaVitalePensionato)
            {
                var quotaCompatibileConMinimoVitale = Math.Max(0m, request.NettoMensile - request.CessioniODelegheInCorso - _options.QuotaMinimaVitalePensionato);
                quotaResidua = Math.Round(Math.Min(quotaResidua, quotaCompatibileConMinimoVitale), 2);
                importoErogabile = Math.Round(ValoreAttualeRendita(quotaResidua, tassoMensile, request.DurataMesi), 2);
                passaggi.Add(new PassaggioCalcolo(
                    "Taglio per quota minima vitale (pensionato)",
                    $"La quota è stata ridotta per garantire al pensionato l'importo minimo intangibile di {_options.QuotaMinimaVitalePensionato:0.00} €, al netto anche di quanto già trattenuto per cessioni/deleghe in corso.",
                    quotaResidua));
                motivazioni.Add(
                    $"Quota residua ridotta a {quotaResidua:0.00} € per garantire la quota minima vitale del pensionato ({_options.QuotaMinimaVitalePensionato:0.00} €), al netto delle cessioni/deleghe già in corso.");
            }
        }

        return new QuotaCedibileResult(
            RataMassima: rataMassima,
            ImportoErogabileStimato: importoErogabile,
            QuotaGiaImpegnata: request.CessioniODelegheInCorso,
            QuotaResidua: quotaResidua,
            VincoloTfrAttivo: vincoloTfrAttivo,
            TfrMinimoResiduo: tfrMinimoResiduo,
            Passaggi: passaggi,
            Motivazioni: motivazioni);
    }

    /// <summary>Valore attuale di una rendita costante posticipata: rata * (1 - (1+i)^-n) / i (rata*n se i = 0).</summary>
    private static decimal ValoreAttualeRendita(decimal rata, decimal tassoMensile, int numeroRate)
    {
        if (rata <= 0m)
            return 0m;

        if (tassoMensile == 0m)
            return rata * numeroRate;

        var fattoreComposto = 1m;
        for (var i = 0; i < numeroRate; i++)
            fattoreComposto *= 1m + tassoMensile;

        return rata * (1m - 1m / fattoreComposto) / tassoMensile;
    }
}
