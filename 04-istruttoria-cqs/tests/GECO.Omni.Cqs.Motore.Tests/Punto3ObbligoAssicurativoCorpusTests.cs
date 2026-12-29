using GECO.Omni.Istruttoria;
using GECO.Omni.Istruttoria.Tools;
using System.Globalization;
using System.Text.Json;
using GECO.Omni.Istruttoria.Core.Definizioni;
using Xunit;

namespace GECO.Omni.Cqs.Motore.Tests;

/// <summary>
/// Punto 3 — obbligo assicurativo art. 54: stessa
/// regola generale di <see cref="CorpusRealeDeterministicoTests"/>/<see cref="Punto2ScadenzaCorpusTests"/>
/// applicata ai 3 nuovi confronti (<c>importo-finanziato-coerente</c>, <c>polizza-capienza-montante</c>,
/// <c>polizza-copre-durata-piano</c>) e al meccanismo di concetto canonico che li rende possibili
/// (<c>MontanteFinanziamento</c>). Documenta anche il residuo esplicito: le due regole polizza sono
/// corrette (la norma vuole <c>&gt;=</c>) ma non ancora esercitate da nessuna violazione reale nel
/// corpus — verificato qui, non ipotizzato, così il giorno in cui smettono di esserlo il test lo dice.
/// </summary>
public sealed class Punto3ObbligoAssicurativoCorpusTests
{
    private static readonly Lazy<DefinizioneFascicolo> Definizione = new(DefinizioniDiRepoTools.Cqs);

    private static readonly (string File, string DocumentoId)[] DocumentiFinanziamento =
    [
        ("Secci.gt.json", "secci"),
        ("ContrattoPianoAmmortamento.gt.json", "contratto-piano-ammortamento"),
        ("AllegatoB1Noipa.gt.json", "allegato-b1-noipa"),
    ];

    public static IEnumerable<object[]> Fascicoli()
    {
        var radice = RepoRootTools.Combina("data", "demo_per_caso");
        foreach (var categoria in Directory.GetDirectories(radice).OrderBy(d => d, StringComparer.Ordinal))
        foreach (var fascicolo in Directory.GetDirectories(categoria).OrderBy(d => d, StringComparer.Ordinal))
        {
            if (File.Exists(Path.Combine(fascicolo, "PolizzaVitaImpiego.gt.json")))
                yield return [Path.GetFileName(fascicolo), fascicolo];
        }
    }

    /// <summary>
    /// I 2 fascicoli costruiti apposta (Punto 3, 31 agosto 2026 — col generatore reale, non a mano,
    /// stesso principio del fixture 07: implausibile solo dove serve) e quale confronto ciascuno deve
    /// violare, in isolamento dall'altro (capienza insufficiente non tocca la durata e viceversa).
    /// "polizza-capitale-diverso-da-montante" (attenzione) è atteso insieme a "polizza-capienza-montante"
    /// sul primo: un capitale insufficiente è anche, per costruzione, diverso dal montante.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string[]> FascicoliCostruitiPerViolare = new Dictionary<string, string[]>
    {
        ["307-privato-polizza-capitale-insufficiente"] = ["polizza-capienza-montante", "polizza-capitale-diverso-da-montante"],
        ["308-privato-polizza-durata-insufficiente"] = ["polizza-copre-durata-piano"],
    };

    private static readonly string[] ConfrontiPolizza =
        ["importo-finanziato-coerente", "polizza-capienza-montante", "polizza-copre-durata-piano", "polizza-capitale-diverso-da-montante"];

    [Theory]
    [MemberData(nameof(Fascicoli))]
    public void Le_regole_polizza_non_bloccano_a_torto_sul_corpus_reale(string nomeFascicolo, string cartellaFascicolo)
    {
        var definizione = Definizione.Value;
        var pratica = CostruisciPraticaMinima(cartellaFascicolo);
        var schema = new DefinizioneSchemaProvider(definizione);
        var engine = new ConfrontoEngine(definizione, schema);

        var valoriPerCampo = ConsolidamentoPratica.ValoriPerCampo(pratica, definizione);
        var contesto = ConsolidamentoPratica.ContestoEspressioni(pratica, definizione);
        var documentiPresenti = pratica.Documenti.Select(d => d.TipoDocumentoId).ToList();

        var esiti = engine.Valuta(valoriPerCampo, contesto, documentiPresenti)
            .Where(e => ConfrontiPolizza.Contains(e.ConfrontoId))
            .ToDictionary(e => e.ConfrontoId, e => e.Esito);

        var violati = esiti.Where(kv => kv.Value == "violato").Select(kv => kv.Key).ToList();

        if (FascicoliCostruitiPerViolare.TryGetValue(nomeFascicolo, out var attesi))
        {
            Assert.Equal(attesi.OrderBy(x => x, StringComparer.Ordinal), violati.OrderBy(x => x, StringComparer.Ordinal));
        }
        else
        {
            Assert.True(violati.Count == 0,
                $"{nomeFascicolo}: {string.Join(", ", violati)} bloccherebbe/segnalerebbe a torto — nessun altro fascicolo del corpus reale ha una polizza insufficiente o un importo finanziato disallineato.");
        }
    }

    /// <summary>
    /// Punto 3, sfumatura di platea — aggiornato lo
    /// stesso giorno, per la ragione che questo test stesso anticipava: "il giorno in cui [la sfumatura]
    /// smette di non essere esercitata, il test lo dice". Le fixture di ground truth
    /// (<c>PolizzaVitaImpiego.gt.json</c>) non avevano <c>CoperturaVita</c>/<c>CoperturaImpiego</c> —
    /// campi obbligatori aggiunti allo schema lo stesso giorno, mai propagati alle fixture (trovato
    /// misurando l'attivazione di <c>campi[].obbligatorio</c>, non da questo test — vedi
    /// <c>CampiObbligatoriNelCorpusTests</c>, il guardiano di processo scritto per questo). Corrette
    /// tutte e 43 (<c>Coperture: "Premorienza e Rischio impiego"</c> su ognuna → entrambi i booleani
    /// derivati veri): le due regole (art. 54, `polizza-copre-vita` sempre, `polizza-copre-rischio-impiego`
    /// solo per chi ha un rapporto di lavoro) sono ora **davvero esercitate** su tutto il corpus, non più
    /// "indeterminato" per mancanza del dato — ed esercitate correttamente: nessun fascicolo di questo
    /// corpus ha una copertura assicurativa insufficiente su QUESTA dimensione (i 2 fascicoli costruiti
    /// per violare, 307/308, lo fanno su capienza/durata — altre due regole, sopra — non su copertura).
    /// </summary>
    [Theory]
    [MemberData(nameof(Fascicoli))]
    public void La_sfumatura_di_platea_e_ora_esercitata_correttamente(string nomeFascicolo, string cartellaFascicolo)
    {
        var definizione = Definizione.Value;
        var pratica = CostruisciPraticaMinima(cartellaFascicolo);
        var schema = new DefinizioneSchemaProvider(definizione);
        var engine = new ConfrontoEngine(definizione, schema);

        var valoriPerCampo = ConsolidamentoPratica.ValoriPerCampo(pratica, definizione);
        var contesto = ConsolidamentoPratica.ContestoEspressioni(pratica, definizione);
        var documentiPresenti = pratica.Documenti.Select(d => d.TipoDocumentoId).ToList();

        var esiti = engine.Valuta(valoriPerCampo, contesto, documentiPresenti)
            .Where(e => e.ConfrontoId is "polizza-copre-vita" or "polizza-copre-rischio-impiego")
            .ToDictionary(e => e.ConfrontoId, e => e.Esito);

        // CoperturaVita è vera su tutte e 43 le fixture (corrette insieme al guardiano) — art. 54 vale
        // per ogni platea, mai una guardia qui: sempre "ok", mai "indeterminato"/"violato".
        Assert.Equal($"ok ({nomeFascicolo})", $"{esiti["polizza-copre-vita"]} ({nomeFascicolo})");

        // CoperturaImpiego è vera su tutte e 43 — per il pensionato la guardia (applica_per_variante)
        // resta comunque falsa (il confronto non si applica: "ok" per costruzione, indipendente dal
        // dato), per le altre platee "ok" perché il dato ora è vero. Stesso esito atteso, cause diverse.
        Assert.Equal($"ok ({nomeFascicolo})", $"{esiti["polizza-copre-rischio-impiego"]} ({nomeFascicolo})");
    }

    /// <summary>Verifica indipendente, non dal codice: i 4 fascicoli (non 2) con sia SECCI sia AllegatoB1Noipa hanno un importo finanziato identico fra i due documenti — il confronto è davvero esercitato, non sempre "assente" per mancanza di un secondo valore.</summary>
    [Fact]
    public void Limporto_finanziato_coerente_e_davvero_esercitato_sui_fascicoli_con_due_documenti()
    {
        var definizione = Definizione.Value;
        var schema = new DefinizioneSchemaProvider(definizione);
        var engine = new ConfrontoEngine(definizione, schema);

        var esercitato = 0;
        foreach (var (nomeFascicolo, cartellaFascicolo) in Fascicoli().Select(o => ((string)o[0], (string)o[1])))
        {
            if (!File.Exists(Path.Combine(cartellaFascicolo, "Secci.gt.json")) || !File.Exists(Path.Combine(cartellaFascicolo, "AllegatoB1Noipa.gt.json")))
                continue;

            var pratica = CostruisciPraticaMinima(cartellaFascicolo);
            var valoriPerCampo = ConsolidamentoPratica.ValoriPerCampo(pratica, definizione);
            var contesto = ConsolidamentoPratica.ContestoEspressioni(pratica, definizione);
            var documentiPresenti = pratica.Documenti.Select(d => d.TipoDocumentoId).ToList();
            var esito = engine.Valuta(valoriPerCampo, contesto, documentiPresenti).Single(e => e.ConfrontoId == "importo-finanziato-coerente");

            Assert.Equal("ok", esito.Esito);
            esercitato++;
        }

        Assert.True(esercitato >= 2, $"Atteso almeno un fascicolo con sia SECCI sia AllegatoB1Noipa (il confronto ha bisogno di due valori per essere esercitato) — trovati {esercitato}.");
    }

    // pensionato -> pensionato-inps, statale -> dipendente-pubblico, privato -> dipendente-privato —
    // stessa mappa di Program.cs (App.IstruttoriaDemoWeb), duplicata qui per lo stesso motivo di
    // LeggiGroundTruth sotto (non condivisa fra progetti Tools/host).
    private static readonly IReadOnlyDictionary<string, string> MappaVariantiLegacy = new Dictionary<string, string>
    {
        ["pensionato"] = "pensionato-inps", ["statale"] = "dipendente-pubblico", ["privato"] = "dipendente-privato",
    };

    private static PraticaGenerica CostruisciPraticaMinima(string cartellaFascicolo)
    {
        var documenti = new List<DocumentoGenerico>();

        var polizza = LeggiGroundTruth(Path.Combine(cartellaFascicolo, "PolizzaVitaImpiego.gt.json"));
        documenti.Add(new DocumentoGenerico("polizza-vita-impiego", "polizza-vita-impiego", "PolizzaVitaImpiego.pdf", "pdf",
            CampiDa(polizza, "polizza-vita-impiego", ["CapitaleAssicurato", "DurataCoperturaMesi", "CoperturaVita", "CoperturaImpiego"])));

        foreach (var (nomeFile, documentoId) in DocumentiFinanziamento)
        {
            var percorso = Path.Combine(cartellaFascicolo, nomeFile);
            if (!File.Exists(percorso))
                continue;
            var gt = LeggiGroundTruth(percorso);
            documenti.Add(new DocumentoGenerico(documentoId, documentoId, nomeFile.Replace(".gt.json", ".pdf"), "pdf",
                CampiDa(gt, documentoId, ["ImportoTotaleCredito", "ImportoFinanziamento", "DurataMesi"])));
        }

        var fascicoloJson = JsonDocument.Parse(File.ReadAllText(Path.Combine(cartellaFascicolo, "fascicolo.json")));
        var platea = fascicoloJson.RootElement.GetProperty("platea").GetString()!;
        var variante = MappaVariantiLegacy.GetValueOrDefault(platea, platea);

        return new PraticaGenerica("corpus-punto3-test", "corpus-punto3-tenant", "cqs", variante, documenti, new DateOnly(2026, 8, 31));
    }

    private static IReadOnlyList<CampoEstrattoGenerico> CampiDa(IReadOnlyDictionary<string, string?> groundTruth, string documentoId, IReadOnlyList<string> campi) =>
        campi.Where(nome => groundTruth.TryGetValue(nome, out var v) && v is not null)
            .Select(nome => new CampoEstrattoGenerico(nome, groundTruth[nome], 1.0, new Provenienza(documentoId, null, null)))
            .ToList();

    /// <summary>Stesso principio di <c>CorpusRealeDeterministicoTests.LeggiGroundTruth</c> — duplicato qui, stessa ragione (non condiviso fra file di test).</summary>
    private static IReadOnlyDictionary<string, string?> LeggiGroundTruth(string percorso)
    {
        using var stream = File.OpenRead(percorso);
        using var documento = JsonDocument.Parse(stream);

        var risultato = new Dictionary<string, string?>();
        foreach (var proprieta in documento.RootElement.EnumerateObject())
        {
            risultato[proprieta.Name] = proprieta.Value.ValueKind switch
            {
                JsonValueKind.String => proprieta.Value.GetString(),
                JsonValueKind.Number => proprieta.Value.GetDecimal().ToString(CultureInfo.InvariantCulture),
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                JsonValueKind.Null => null,
                _ => proprieta.Value.GetRawText(),
            };
        }

        return risultato;
    }
}
