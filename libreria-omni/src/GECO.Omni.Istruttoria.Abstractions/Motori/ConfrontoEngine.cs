using System.Globalization;

namespace GECO.Omni.Istruttoria;

/// <summary>Il valore grezzo (stringa) di un campo così come estratto da un documento specifico.</summary>
/// <param name="DocumentoId">L'id del <em>tipo</em> di documento (non un'istanza) — la stessa convenzione di <c>DocumentoPratica.Id</c> nel corpus canonico, dove un documento per tipo è il caso normale.</param>
/// <param name="Valore">Il valore grezzo come stringa, o <c>null</c> se il campo non è stato estratto da questo documento.</param>
public sealed record ValoreDocumento(string DocumentoId, string? Valore);

/// <summary>Esito di un confronto (spec §5.1, <c>ConfrontoEvent.Esito</c>): <c>ok</c> | <c>violato</c> | <c>indeterminato</c>. <see cref="Famiglia"/> è <see cref="FamigliaConfrontoValori.DiConfronto"/> — Punto 3, ORDINE-LAVORO-PRODOTTO-CQS.md, 31 agosto 2026.</summary>
public sealed record EsitoConfronto(string ConfrontoId, string Nome, string Esito, string Gravita, string? Dettaglio, string Famiglia);

/// <summary>
/// Valuta i <c>confronti[]</c> di una definizione (spec §3.2): i 4 tipi (tolleranza, uguaglianza,
/// espressione, presenza), il filtro per <c>periodo</c> (spec §3.3 — non confronta grandezze di
/// periodo diverso, es. una trattenuta mensile con una annua) e <c>esclusi_da_confronto_automatico</c>
/// come valvola di sicurezza residua. Sostituisce <c>CrossDocumentReconciler</c> cablato (join per
/// nome esatto, senza nozione di periodo) per i tipi tolleranza/uguaglianza, e introduce
/// espressione/presenza — nuovi nel motore generico.
/// </summary>
public sealed class ConfrontoEngine(DefinizioneFascicolo definizione, IDefinizioneSchemaProvider schema)
{
    /// <param name="valoriPerCampo">Ogni valore grezzo dello stesso nome logico di campo, per ciascun documento che lo contiene.</param>
    /// <param name="contesto">I valori consolidati (spec §3.6) per la valutazione dei confronti di tipo espressione/presenza e delle guardie <c>quando</c>.</param>
    /// <param name="documentiPresenti">Gli id dei documenti riconosciuti nella pratica.</param>
    public IReadOnlyList<EsitoConfronto> Valuta(
        IReadOnlyDictionary<string, IReadOnlyList<ValoreDocumento>> valoriPerCampo,
        IReadOnlyDictionary<string, Valore> contesto,
        IReadOnlyCollection<string> documentiPresenti)
    {
        var esiti = new List<EsitoConfronto>();
        foreach (var confronto in definizione.Confronti)
        {
            var esito = ValutaUno(confronto, valoriPerCampo, contesto, documentiPresenti);
            if (esito is not null)
                esiti.Add(esito);
        }
        return esiti;
    }

    private EsitoConfronto? ValutaUno(
        Confronto c,
        IReadOnlyDictionary<string, IReadOnlyList<ValoreDocumento>> valoriPerCampo,
        IReadOnlyDictionary<string, Valore> contesto,
        IReadOnlyCollection<string> documentiPresenti)
    {
        var esitoGuardia = ValutaGuardia(c, contesto);
        if (esitoGuardia == EsitoCondizione.Falso)
            return Esito(c, "ok", null);
        if (esitoGuardia == EsitoCondizione.Indeterminato)
            return Esito(c, "indeterminato", "Non è possibile determinare se questa condizione si applica.");

        return c.Tipo switch
        {
            TipoConfrontoValori.Tolleranza => ValutaTolleranza(c, valoriPerCampo),
            TipoConfrontoValori.Uguaglianza => ValutaUguaglianza(c, valoriPerCampo),
            TipoConfrontoValori.Espressione => ValutaEspressione(c, contesto),
            TipoConfrontoValori.Presenza => ValutaPresenza(c, documentiPresenti),
            // Tappa 1.3: un tipo sconosciuto qui disattivava il
            // confronto in silenzio — nessun esito, nessun log, indistinguibile da "tutto ok". V26
            // (DefinizioneValidator) impedisce già questo caso al caricamento; questo throw è la difesa
            // in profondità per il caso in cui V26 non coprisse un percorso futuro.
            _ => throw new InvalidOperationException($"Confronto '{c.Id}': tipo '{c.Tipo}' non riconosciuto."),
        };
    }

    /// <summary>
    /// Punto 3: un solo punto decide se un confronto si
    /// applica — <see cref="Confronto.ApplicaPerVariante"/> (limitazione per variante, esaustiva e
    /// validata al caricamento da V34/V35) oppure <see cref="Confronto.Quando"/> (ogni altra guardia,
    /// mai su 'variante'). 'variante' non risolta dal contesto (mai dovrebbe accadere — la pipeline la
    /// valorizza sempre da <c>PraticaGenerica.Variante</c> — ma un buco qui è un difetto a monte da
    /// mostrare, non da silenziare) e una chiave assente dalla mappa (V34 lo impedisce per una variante
    /// dichiarata: se accade è perché il contesto porta un valore fuori dal vocabolario chiuso) prendono
    /// lo STESSO trattamento di un <c>quando</c> indeterminato — stesso ramo del chiamante, non uno
    /// parallelo, cosí le due guardie non possono divergere nel tempo su questo punto.
    /// </summary>
    private static EsitoCondizione ValutaGuardia(Confronto c, IReadOnlyDictionary<string, Valore> contesto)
    {
        if (c.ApplicaPerVariante is { Count: > 0 } mappa)
        {
            var varianteValore = contesto.GetValueOrDefault("variante", Valore.Indeterminato);
            if (varianteValore.Tipo != TipoValore.Stringa)
                return EsitoCondizione.Indeterminato;
            return mappa.TryGetValue(varianteValore.Stringa!, out var applica)
                ? (applica ? EsitoCondizione.Vero : EsitoCondizione.Falso)
                : EsitoCondizione.Indeterminato;
        }

        return c.Quando is { Length: > 0 } quando ? Valutatore.ValutaCondizione(quando, contesto) : EsitoCondizione.Vero;
    }

    private EsitoConfronto? ValutaTolleranza(Confronto c, IReadOnlyDictionary<string, IReadOnlyList<ValoreDocumento>> valoriPerCampo)
    {
        // Tappa 1.3: prima questo `null` copriva insieme due cause
        // ben diverse — "campo assente dalla definizione" (errore di configurazione, ora esplicito)
        // e "campo in esclusi_da_confronto_automatico" (valvola dichiarata, spec §3.3 — resta silenziosa
        // di proposito). Indistinguibili al chiamante non è mai stato l'obiettivo.
        if (c.Campo is not { Length: > 0 } campo)
            throw new InvalidOperationException($"Confronto '{c.Id}' di tipo 'tolleranza' non dichiara 'campo'.");
        if (definizione.EsclusiDaConfrontoAutomatico.Contains(campo))
            return null;

        if (!valoriPerCampo.TryGetValue(campo, out var valori) || valori.Count == 0)
            return Esito(c, "ok", null);

        // Punto Policy Cliente: il vecchio
        // `?? 0.05` copriva in silenzio un confronto che non dichiarava la propria tolleranza — lo
        // stesso difetto di classe di Tappa 1.3 sopra, in una forma diversa. Un confronto senza
        // tolleranza dichiarata è ora un errore di caricamento (V36, `DefinizioneLoader.RisolviConfronti`
        // — Istruttoria.Core) prima ancora di raggiungere questo motore: quando `TolleranzaRelativaPolicy`
        // è dichiarato, `DefinizioneLoader` bakea qui il valore risolto dalla policy in vigore — il
        // motore resta puro, non sa che la policy esiste, vede solo un numero già deciso. Questo throw è
        // difesa in profondità (Tappa 1.3), mai il percorso atteso: verificato su tutti i 12 prodotti
        // reali (`LibreriaProdottiValidaTests`, Parity.Tests) che nessuno lo esercita davvero.
        if (c.TolleranzaRelativa is not { } tolleranzaDouble)
            throw new InvalidOperationException($"Confronto '{c.Id}' di tipo 'tolleranza' non ha una tolleranza risolta (né 'tolleranza_relativa' né 'tolleranza_relativa_policy') — V36 avrebbe dovuto impedirlo al caricamento.");
        var tolleranza = (decimal)tolleranzaDouble;
        var conParsedEPeriodo = valori
            .Select(v => (v.DocumentoId, Periodo: PeriodoDi(v.DocumentoId, campo), Parsed: TryParseDecimal(v.Valore)))
            .Where(v => v.Parsed is not null)
            .ToList();

        foreach (var gruppo in conParsedEPeriodo.GroupBy(v => v.Periodo ?? ""))
        {
            var lista = gruppo.ToList();
            if (lista.Count < 2)
                continue;

            var riferimento = lista[0];
            foreach (var altro in lista.Skip(1))
            {
                var scostamento = riferimento.Parsed!.Value == 0m
                    ? (altro.Parsed!.Value == 0m ? 0m : 1m)
                    : Math.Abs(altro.Parsed!.Value - riferimento.Parsed!.Value) / Math.Abs(riferimento.Parsed!.Value);

                if (scostamento > tolleranza)
                {
                    return Esito(c, "violato",
                        $"Campo '{campo}' incoerente tra '{riferimento.DocumentoId}' ({riferimento.Parsed:0.00}) e " +
                        $"'{altro.DocumentoId}' ({altro.Parsed:0.00}): scostamento {scostamento:P1}, sopra la tolleranza {tolleranza:P0}.");
                }
            }
        }

        return Esito(c, "ok", null);
    }

    private EsitoConfronto? ValutaUguaglianza(Confronto c, IReadOnlyDictionary<string, IReadOnlyList<ValoreDocumento>> valoriPerCampo)
    {
        // Tappa 1.3: stessa distinzione di ValutaTolleranza sopra.
        if (c.Campo is not { Length: > 0 } campo)
            throw new InvalidOperationException($"Confronto '{c.Id}' di tipo 'uguaglianza' non dichiara 'campo'.");
        if (definizione.EsclusiDaConfrontoAutomatico.Contains(campo))
            return null;

        if (!valoriPerCampo.TryGetValue(campo, out var valori) || valori.Count < 2)
            return Esito(c, "ok", null);

        // Tappa 1.3 validava già il vocabolario di c.Normalizza (V28) —
        // ComparatoreValori non lo rivalida (nessun accesso a NormalizzaValori.Tutti lì), difesa in
        // profondità già coperta qui.
        var sconosciuto = c.Normalizza?.FirstOrDefault(n => !NormalizzaValori.Tutti.Contains(n));
        if (sconosciuto is not null)
            throw new InvalidOperationException($"Token 'normalizza' sconosciuto: '{sconosciuto}'.");

        // Punto 0: prima confrontava le stringhe grezze
        // normalizzate (maiuscolo/senza_spazi) — corretto per testo, ma un 'uguaglianza' su un campo
        // tipo: date confrontava "2021-09-26" e "26/09/2021" carattere per carattere: mai uguali, anche
        // se rappresentano lo stesso giorno. ComparatoreValori è lo stesso confronto tipo-aware usato da
        // ConsolidamentoPratica.RilevaDisaccordi (Punto 0) — un concetto, un posto solo.
        var tipoCampo = schema.Campo(campo)?.Tipo;
        var riferimento = valori[0].Valore;
        var discordanti = valori.Skip(1)
            .Any(v => !ComparatoreValori.ValoriEquivalenti(riferimento, v.Valore, tipoCampo, c.Normalizza));

        return !discordanti
            ? Esito(c, "ok", null)
            : Esito(c, "violato", $"Campo '{campo}' non è uguale su tutti i documenti: " +
                string.Join(", ", valori.Select(v => $"{v.DocumentoId}='{v.Valore}'")) + ".");
    }

    private static EsitoConfronto? ValutaEspressione(Confronto c, IReadOnlyDictionary<string, Valore> contesto)
    {
        // Tappa 1.3: un confronto di tipo 'espressione' senza
        // 'espressione' dichiarata non ha una lettura legittima (a differenza del campo escluso di
        // ValutaTolleranza/ValutaUguaglianza) — è sempre un errore di configurazione.
        if (c.Espressione is not { Length: > 0 } espressione)
            throw new InvalidOperationException($"Confronto '{c.Id}' di tipo 'espressione' non dichiara 'espressione'.");

        // D1.3: prima di questo cambio, un confronto violato
        // motivava solo con la 'spiegazione' statica dello YAML — mai coi valori reali che avevano fatto
        // fallire la condizione. ValutatoreConPassaggi (Espressioni/, condivisa con CalcoloRunner) espone
        // ogni passaggio intermedio decimale: li appendiamo alla spiegazione, così "non torna" diventa
        // "non torna, ed ecco i numeri".
        var (esito, passaggi) = ValutatoreConPassaggi.ValutaCondizione(espressione, contesto);
        return esito switch
        {
            EsitoCondizione.Vero => Esito(c, "ok", null),
            EsitoCondizione.Falso => Esito(c, "violato", ConDettaglioNumerico(c.Spiegazione ?? $"La condizione '{espressione}' non è verificata.", passaggi)),
            _ => Esito(c, "indeterminato", "Dati insufficienti per valutare questa condizione."),
        };
    }

    private static string ConDettaglioNumerico(string spiegazione, IReadOnlyList<PassaggioCalcolo> passaggi)
    {
        if (passaggi.Count == 0)
            return spiegazione;
        var valori = string.Join(", ", passaggi.Select(p => $"{p.Nome} = {p.Valore.ToString("0.00", CultureInfo.InvariantCulture)}"));
        return $"{spiegazione} Valori: {valori}.";
    }

    private static EsitoConfronto? ValutaPresenza(Confronto c, IReadOnlyCollection<string> documentiPresenti)
    {
        // Tappa 1.3: un confronto di tipo 'presenza' senza
        // 'richiedi_documento' dichiarato è sempre un errore di configurazione.
        if (c.RichiediDocumento is not { Length: > 0 } documentoId)
            throw new InvalidOperationException($"Confronto '{c.Id}' di tipo 'presenza' non dichiara 'richiedi_documento'.");

        return documentiPresenti.Contains(documentoId)
            ? Esito(c, "ok", null)
            : Esito(c, "violato", $"È richiesto il documento '{documentoId}' ma non è presente.");
    }

    private string? PeriodoDi(string documentoId, string nomeCampo) =>
        schema.Documento(documentoId)?.Campi.FirstOrDefault(campo => campo.Nome == nomeCampo)?.Periodo;

    private static decimal? TryParseDecimal(string? valore) => ComparatoreValori.ProvaAnalizzaDecimale(valore);

    private static EsitoConfronto Esito(Confronto c, string esito, string? dettaglio) =>
        new(c.Id, c.Nome, esito, c.Gravita, dettaglio, FamigliaConfrontoValori.DiConfronto(c));
}
