using GECO.Omni.Istruttoria;
using GECO.Omni.Istruttoria.Tools;
using System.Globalization;
using System.Text.Json;
using GECO.Omni.Istruttoria.Core.Definizioni;
using Xunit;

namespace GECO.Omni.Cqs.Motore.Tests;

/// <summary>
/// D1.3, regola generale del punto 5: "nessuna soglia
/// bloccante entra senza essere stata passata su TUTTO il corpus prima, e quella verifica dev'essere
/// un TEST, non un controllo fatto una volta". Gira le 5 regole deterministiche migrate dalla rubrica
/// del giudice (<c>retribuzione-annua-quadra</c>, <c>retribuzione-annua-quadra-cu</c>,
/// <c>coerenza-reddito-pensione</c>, <c>intervallo-temporale-coerente</c>, <c>tfr-plausibile</c> — tutte
/// in <c>data/definizioni/prodotti/cqs.yaml</c>) contro ogni fascicolo reale di
/// <c>data/demo_per_caso/</c>, con la definizione <c>cqs.yaml</c> vera (non una definizione minima ad
/// hoc) e i motori reali (<c>ConfrontoEngine</c>, <c>ConsolidamentoPratica</c>). Fallisce il giorno in
/// cui una di queste regole blocca a torto un fascicolo legittimo, o smette di catturare una delle due
/// anomalie pianificate (categoria 08 → TFR, categoria 05 → reddito/pensione).
/// </summary>
public sealed class CorpusRealeDeterministicoTests
{
    private const string RegolaTfr = "tfr-plausibile";
    private const string RegolaRedditoPensione = "coerenza-reddito-pensione";

    private static readonly string[] NuoveRegole =
    [
        "retribuzione-annua-quadra", "retribuzione-annua-quadra-cu", RegolaRedditoPensione,
        "intervallo-temporale-coerente", RegolaTfr,
    ];

    private static readonly Lazy<DefinizioneFascicolo> Definizione = new(DefinizioniDiRepoTools.Cqs);

    public static IEnumerable<object[]> Fascicoli()
    {
        var radice = RepoRootTools.Combina("data", "demo_per_caso");
        foreach (var categoria in Directory.GetDirectories(radice).OrderBy(d => d, StringComparer.Ordinal))
        foreach (var fascicolo in Directory.GetDirectories(categoria).OrderBy(d => d, StringComparer.Ordinal))
        {
            if (File.Exists(Path.Combine(fascicolo, "fascicolo.json")))
                yield return [Path.GetFileName(categoria), fascicolo];
        }
    }

    /// <summary>
    /// Punto 0: "il primo valore non-null
    /// incontrato scorrendo i documenti" era order-dependent — lo stesso fascicolo poteva consolidarsi
    /// diversamente a seconda di come arrivavano i documenti (mai osservato nel percorso galleria, dove
    /// l'ordine è fisso da <c>fascicolo.json</c>, ma reale nel percorso di caricamento libero, dove
    /// l'ordine viene dalla richiesta multipart). Dopo il fix, un campo **non coperto da un
    /// confronti[] dichiarato** non dipende più dall'ordine: se i documenti concordano il valore è lo
    /// stesso comunque, se non concordano diventa sempre <c>Indeterminato</c> comunque.
    ///
    /// **Residuo noto, non toccato da questo giro, verificato non essere silenzioso**: campi GIÀ
    /// coperti da un confronto dichiarato (es. <c>RitenuteIrpef</c>/<c>Addizionali</c>, che il
    /// confronto stesso confronta solo entro lo stesso <c>periodo</c> — mensile su BustaPaga, annuo su
    /// CertificazioneUnica, "la stessa etichetta per due grandezze diverse", `data/definizioni/CLAUDE.md`)
    /// restano scelti col criterio "primo valore" in `ContestoEspressioni`, quindi ancora
    /// order-dependent lì. Non esteso qui: nessun `calcoli[]`/`confronti[].espressione` oggi legge
    /// questi campi da quel percorso (solo dal confronto tolleranza, che è già period-aware per conto
    /// suo) — un vero secondo intervento (consolidamento per-periodo, non solo per-nome-campo) è
    /// materia per quando un consumatore reale lo eserciterà, non un'estensione speculativa ora.
    /// Esclusi esplicitamente da questo test per lo stesso motivo di `RilevaDisaccordi`: un campo con
    /// un confronto dichiarato è già sotto la sua responsabilità, non sotto quella di questo fix.
    /// </summary>
    [Theory]
    [MemberData(nameof(Fascicoli))]
    public void Il_consolidamento_e_invariante_allordine_dei_documenti(string categoria, string cartellaFascicolo)
    {
        var definizione = Definizione.Value;
        var pratica = CostruisciPratica(cartellaFascicolo);
        if (pratica.Documenti.Count < 2)
            return;

        var campiConConfronto = definizione.Confronti
            .Where(c => c.Tipo is TipoConfrontoValori.Uguaglianza or TipoConfrontoValori.Tolleranza)
            .Select(c => c.Campo)
            .Where(c => c is not null)
            .ToHashSet();

        var ascendente = pratica with { Documenti = pratica.Documenti.OrderBy(d => d.TipoDocumentoId, StringComparer.Ordinal).ToList() };
        var discendente = pratica with { Documenti = pratica.Documenti.OrderByDescending(d => d.TipoDocumentoId, StringComparer.Ordinal).ToList() };

        var contestoA = ConsolidamentoPratica.ContestoEspressioni(ascendente, definizione);
        var contestoB = ConsolidamentoPratica.ContestoEspressioni(discendente, definizione);

        Assert.Equal(contestoA.Keys.OrderBy(k => k, StringComparer.Ordinal), contestoB.Keys.OrderBy(k => k, StringComparer.Ordinal));
        foreach (var chiave in contestoA.Keys)
        {
            if (campiConConfronto.Contains(chiave))
                continue;

            Assert.True(contestoA[chiave].Equals(contestoB[chiave]),
                $"{cartellaFascicolo} (categoria '{categoria}'): il campo '{chiave}' consolida in modo diverso a seconda " +
                $"dell'ordine dei documenti (ascendente={Descrivi(contestoA[chiave])}, discendente={Descrivi(contestoB[chiave])}).");
        }
    }

    /// <summary>Punto 0: nessun disaccordo critico deve scattare a torto sui 41 fascicoli reali — bloccherebbe una pratica legittima.</summary>
    [Theory]
    [MemberData(nameof(Fascicoli))]
    public void Nessun_disaccordo_critico_falso_positivo_sul_corpus_reale(string categoria, string cartellaFascicolo)
    {
        var definizione = Definizione.Value;
        var pratica = CostruisciPratica(cartellaFascicolo);

        var critici = ConsolidamentoPratica.RilevaDisaccordi(pratica, definizione).Where(d => d.Critico).ToList();

        Assert.True(critici.Count == 0,
            $"{cartellaFascicolo} (categoria '{categoria}'): disaccordo critico non atteso su {string.Join(", ", critici.Select(d => d.Campo))} — " +
            "bloccherebbe a torto un fascicolo del corpus reale.");
    }

    /// <summary>
    /// Punto 0 — il debito su RitenuteIrpef/Addizionali (ordine dei documenti ancora rilevante nel
    /// percorso generico, periodo mensile/annuo non gestito da <c>ContestoEspressioni</c> — vedi
    /// <see cref="Il_consolidamento_e_invariante_allordine_dei_documenti"/>) non resta solo un commento:
    /// se un giorno un <c>calcoli[]</c> o un <c>confronti[].espressione</c> comincia a leggere uno di
    /// questi due campi, questo test fallisce con la condizione d'innesco per nome, PRIMA che il
    /// problema arrivi in produzione come un altro P0 — non dopo che qualcuno lo scopre da un fascicolo
    /// reale.
    /// </summary>
    [Fact]
    public void RitenuteIrpef_e_Addizionali_non_sono_ancora_usati_dal_percorso_order_dependent()
    {
        var definizione = Definizione.Value;
        string[] campiADebito = ["RitenuteIrpef", "Addizionali"];

        foreach (var calcolo in definizione.Calcoli)
        foreach (var campo in campiADebito)
        {
            Assert.False(calcolo.Input.Contains(campo),
                $"Il calcolo '{calcolo.Id}' legge '{campo}' come input — questo campo è order-dependent nel " +
                "percorso generico (ContestoEspressioni non è consapevole del periodo mensile/annuo, vedi " +
                "Il_consolidamento_e_invariante_allordine_dei_documenti). Risolvi l'order-dependency PRIMA " +
                "di usarlo qui, non dopo.");
        }

        foreach (var confronto in definizione.Confronti.Where(c => c.Tipo == TipoConfrontoValori.Espressione))
        foreach (var campo in campiADebito)
        {
            Assert.False(confronto.Espressione?.Contains(campo, StringComparison.Ordinal) ?? false,
                $"Il confronto '{confronto.Id}' (tipo espressione) referenzia '{campo}' — questo campo è " +
                "order-dependent nel percorso generico (ContestoEspressioni non è consapevole del periodo " +
                "mensile/annuo, vedi Il_consolidamento_e_invariante_allordine_dei_documenti). Risolvi " +
                "l'order-dependency PRIMA di usarlo qui, non dopo.");
        }
    }

    private static string Descrivi(Valore v) => v.Tipo switch
    {
        TipoValore.Decimale => $"decimale:{v.Decimale}",
        TipoValore.Stringa => $"stringa:'{v.Stringa}'",
        TipoValore.Booleano => $"booleano:{v.Booleano}",
        TipoValore.Data => $"data:{v.Data:yyyy-MM-dd}",
        TipoValore.Nullo => "null",
        _ => "indeterminato",
    };

    [Theory]
    [MemberData(nameof(Fascicoli))]
    public void Nessun_falso_positivo_e_le_anomalie_pianificate_restano_catturate(string categoria, string cartellaFascicolo)
    {
        var definizione = Definizione.Value;
        var pratica = CostruisciPratica(cartellaFascicolo);
        var schema = new DefinizioneSchemaProvider(definizione);
        var engine = new ConfrontoEngine(definizione, schema);

        var valoriPerCampo = ConsolidamentoPratica.ValoriPerCampo(pratica, definizione);
        var contesto = ConsolidamentoPratica.ContestoEspressioni(pratica, definizione);
        var documentiPresenti = pratica.Documenti.Select(d => d.TipoDocumentoId).ToList();

        var esiti = engine.Valuta(valoriPerCampo, contesto, documentiPresenti)
            .Where(e => NuoveRegole.Contains(e.ConfrontoId))
            .ToDictionary(e => e.ConfrontoId, e => e.Esito);

        if (categoria == "08-incoerenza-anzianita-tfr")
        {
            var esitoTfr = esiti.GetValueOrDefault(RegolaTfr, "assente");
            Assert.True(esitoTfr == "violato",
                $"{cartellaFascicolo}: l'anomalia TFR pianificata (categoria 08) non è stata catturata (esito '{esitoTfr}').");
        }
        else if (categoria == "05-incoerenza-cu-busta")
        {
            var esitoReddito = esiti.GetValueOrDefault(RegolaRedditoPensione, "assente");
            Assert.True(esitoReddito == "violato",
                $"{cartellaFascicolo}: l'incoerenza reddito/pensione pianificata (categoria 05) non è stata catturata (esito '{esitoReddito}').");
        }
        else
        {
            var falsiPositivi = esiti.Where(kv => kv.Value == "violato").Select(kv => kv.Key).ToList();
            Assert.True(falsiPositivi.Count == 0,
                $"{cartellaFascicolo} (categoria '{categoria}', legittimo): {string.Join(", ", falsiPositivi)} bloccherebbe a torto un fascicolo che non testa quell'anomalia.");
        }
    }

    private static readonly string[] FormatiImporto = ["virgola", "italiano", "inglese"];

    public static IEnumerable<object[]> FascicoliEFormatiImporto() =>
        Fascicoli().SelectMany(f => FormatiImporto.Select(formato => new object[] { f[0], f[1], formato }));

    /// <summary>
    /// D10 (osservato il 21 settembre 2026): i PDF del corpus stampano ogni importo in formato italiano
    /// ("26.429,13"), e il modello li copia a volte così, a volte in forma canonica — nella stessa
    /// esecuzione le due tornate di lettura possono scrivere lo stesso importo in due modi. Su
    /// <c>01-mezzetta</c> "17485,00" veniva letto come 1.748.500 e bloccava una pratica pulita
    /// (<c>coerenza-reddito-pensione</c>). Per ogni fascicolo reale e ognuno dei tre formati
    /// (<c>17485,00</c>, <c>17.485,00</c>, <c>17,485.00</c>) riscrive TUTTI i campi decimali dei documenti e
    /// pretende che ogni confronto dia lo stesso esito e che i valori consolidati per il calcolo siano
    /// identici a quelli della forma canonica. Prima della correzione fallisce su quasi ogni fascicolo.
    /// </summary>
    [Theory]
    [MemberData(nameof(FascicoliEFormatiImporto))]
    public void Il_formato_con_cui_il_modello_scrive_gli_importi_non_cambia_gli_esiti(string categoria, string cartellaFascicolo, string formato)
    {
        var definizione = Definizione.Value;
        var canonica = CostruisciPratica(cartellaFascicolo);
        var riscritta = RiscriviImporti(canonica, definizione, formato);

        var esitiCanonici = EsitiPerConfronto(canonica, definizione);
        var esitiRiscritti = EsitiPerConfronto(riscritta, definizione);
        Assert.True(esitiCanonici == esitiRiscritti,
            $"{cartellaFascicolo} (categoria '{categoria}', formato '{formato}'): gli esiti dei confronti cambiano col formato degli importi.\n" +
            $"  canonico:  {esitiCanonici}\n  riscritto: {esitiRiscritti}");

        Assert.Equal(
            ConsolidamentoPratica.ValoriDecimaliConsolidati(canonica, definizione),
            ConsolidamentoPratica.ValoriDecimaliConsolidati(riscritta, definizione));
    }

    private static string EsitiPerConfronto(PraticaGenerica pratica, DefinizioneFascicolo definizione)
    {
        var engine = new ConfrontoEngine(definizione, new DefinizioneSchemaProvider(definizione));
        var esiti = engine.Valuta(
            ConsolidamentoPratica.ValoriPerCampo(pratica, definizione),
            ConsolidamentoPratica.ContestoEspressioni(pratica, definizione),
            pratica.Documenti.Select(d => d.TipoDocumentoId).ToList());
        return string.Join("; ", esiti.OrderBy(e => e.ConfrontoId, StringComparer.Ordinal).Select(e => $"{e.ConfrontoId}={e.Esito}"));
    }

    private static PraticaGenerica RiscriviImporti(PraticaGenerica pratica, DefinizioneFascicolo definizione, string formato)
    {
        var schema = new DefinizioneSchemaProvider(definizione);
        var italiano = new NumberFormatInfo { NumberGroupSeparator = ".", NumberDecimalSeparator = "," };
        var inglese = new NumberFormatInfo { NumberGroupSeparator = ",", NumberDecimalSeparator = "." };

        string Riformatta(string valore) => decimal.Parse(valore, CultureInfo.InvariantCulture) switch
        {
            var d when formato == "virgola" => d.ToString("F2", CultureInfo.InvariantCulture).Replace('.', ','),
            var d when formato == "italiano" => d.ToString("N2", italiano),
            var d => d.ToString("N2", inglese),
        };

        var documenti = pratica.Documenti.Select(documento => documento with
        {
            Campi = documento.Campi
                .Select(c => c.Valore is not null && schema.Campo(c.Nome)?.Tipo == TipoCampoValori.Decimale
                    ? c with { Valore = Riformatta(c.Valore) }
                    : c)
                .ToList(),
        }).ToList();
        return pratica with { Documenti = documenti };
    }

    private static readonly (string File, string TipoDocumentoId)[] MappaturaDocumenti =
    [
        ("BustaPaga", "busta-paga"),
        ("CertificatoStipendioQuotaCedibile", "certificato-stipendio-quota-cedibile"),
        ("CertificazioneUnica", "certificazione-unica"),
        ("ObisM", "obis-m"),
        ("CedolinoPensione", "cedolino-pensione"),
        ("ComunicazioneCedibilitaInps", "comunicazione-cedibilita-inps"),
    ];

    private static PraticaGenerica CostruisciPratica(string cartellaFascicolo)
    {
        var documenti = new List<DocumentoGenerico>();
        foreach (var (file, tipoDocumentoId) in MappaturaDocumenti)
        {
            var percorso = Path.Combine(cartellaFascicolo, $"{file}.gt.json");
            if (!File.Exists(percorso))
                continue;

            var campi = LeggiGroundTruth(percorso)
                .Where(kv => kv.Value is not null)
                .Select(kv => new CampoEstrattoGenerico(kv.Key, kv.Value, 1.0, new Provenienza(tipoDocumentoId, null, null)))
                .ToList();
            documenti.Add(new DocumentoGenerico(tipoDocumentoId, tipoDocumentoId, $"{file}.pdf", "pdf", campi));
        }

        var variante = cartellaFascicolo.Contains("pensionato", StringComparison.OrdinalIgnoreCase) ? "pensionato-inps"
            : cartellaFascicolo.Contains("statale", StringComparison.OrdinalIgnoreCase) ? "dipendente-pubblico"
            : "dipendente-privato";

        // DataIstruttoria: placeholder, non ancora la data reale di istruttoria (Punto 2,
        // ORDINE-LAVORO-PRODOTTO-CQS.md, 31 agosto 2026 — la distribuzione delle date del corpus è in
        // corso, "accendere" i confronti di scadenza contro dati reali attende quella verifica).
        // Innocuo per questo test specifico: MappaturaDocumenti sopra non include DocumentoIdentita né
        // AllegatoB1Noipa, e i .gt.json di ComunicazioneCedibilitaInps non hanno ancora DataEmissione/
        // ValiditaGiorni — i 6 confronti di scadenza restano "indeterminato" qui qualunque sia il valore.
        return new PraticaGenerica("corpus-test", "corpus-test-tenant", "cqs", variante, documenti, new DateOnly(2026, 8, 31));
    }

    /// <summary>Stesso principio di <c>GroundTruth.Leggi</c> (Istruttoria.Parity.Tests) — duplicato qui perché quel file vive in un altro progetto di test e non è condiviso.</summary>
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
