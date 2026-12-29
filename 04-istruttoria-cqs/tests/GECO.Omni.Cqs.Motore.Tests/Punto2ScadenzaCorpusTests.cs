using GECO.Omni.Istruttoria;
using GECO.Omni.Istruttoria.Tools;
using System.Globalization;
using System.Text.Json;
using GECO.Omni.Istruttoria.Core.Definizioni;
using Xunit;

namespace GECO.Omni.Cqs.Motore.Tests;

/// <summary>
/// Punto 2: stessa regola generale di
/// <see cref="CorpusRealeDeterministicoTests"/> ("nessuna soglia bloccante entra senza essere stata
/// passata su TUTTO il corpus prima") applicata ai 7 confronti di scadenza documenti
/// (<c>documento-identita-scaduto</c>/<c>-in-scadenza</c>, <c>comunicazione-cedibilita-scaduta</c>/
/// <c>-in-scadenza</c>, <c>allegato-b1-scaduto</c>/<c>-in-scadenza</c>, <c>documento-non-emesso-nel-futuro</c>).
/// Non riusa <c>CorpusRealeDeterministicoTests.CostruisciPratica</c> di proposito: quell'helper non
/// include DocumentoIdentita/AllegatoB1Noipa (irrilevanti alle 5 regole D1.3 che verifica) e usa una
/// <c>DataIstruttoria</c> segnaposto — qui serve la <c>data_istruttoria</c> REALE dichiarata in
/// <c>fascicolo.json</c> per ciascun fascicolo, la stessa che userebbe la galleria dal vivo.
/// </summary>
public sealed class Punto2ScadenzaCorpusTests
{
    private static readonly string[] RegoleScadenza =
    [
        "documento-identita-scaduto", "documento-identita-in-scadenza",
        "comunicazione-cedibilita-scaduta", "comunicazione-cedibilita-in-scadenza",
        "allegato-b1-scaduto", "allegato-b1-in-scadenza",
        // Punto 3 (31 agosto 2026): 'documento-non-emesso-nel-futuro' era un solo confronto su un nome
        // di campo condiviso per errore (DataEmissione) fra ComunicazioneCedibilitaInps e
        // AllegatoB1Noipa — split in due, uno per documento, dopo la correzione dei nomi.
        "comunicazione-cedibilita-non-emessa-nel-futuro", "allegato-b1-non-emesso-nel-futuro",
    ];

    private static readonly HashSet<string> DocScadutoSpeciali =
    [
        "291-pensionato-doc-scaduto-cerquiglini",
        "286-statale-doc-scaduto-morellato",
        "285-privato-doc-scaduto-ferrucci",
    ];

    private static readonly Lazy<DefinizioneFascicolo> Definizione = new(DefinizioniDiRepoTools.Cqs);

    public static IEnumerable<object[]> Fascicoli()
    {
        var radice = RepoRootTools.Combina("data", "demo_per_caso");
        foreach (var categoria in Directory.GetDirectories(radice).OrderBy(d => d, StringComparer.Ordinal))
        foreach (var fascicolo in Directory.GetDirectories(categoria).OrderBy(d => d, StringComparer.Ordinal))
        {
            if (File.Exists(Path.Combine(fascicolo, "fascicolo.json")))
                yield return [Path.GetFileName(fascicolo), fascicolo];
        }
    }

    [Theory]
    [MemberData(nameof(Fascicoli))]
    public void Le_regole_di_scadenza_non_bloccano_a_torto_e_catturano_lidentita_scaduta(string nomeFascicolo, string cartellaFascicolo)
    {
        var definizione = Definizione.Value;
        var pratica = CostruisciPraticaMinima(cartellaFascicolo);
        var schema = new DefinizioneSchemaProvider(definizione);
        var engine = new ConfrontoEngine(definizione, schema);

        var valoriPerCampo = ConsolidamentoPratica.ValoriPerCampo(pratica, definizione);
        var contesto = ConsolidamentoPratica.ContestoEspressioni(pratica, definizione);
        var documentiPresenti = pratica.Documenti.Select(d => d.TipoDocumentoId).ToList();

        var esiti = engine.Valuta(valoriPerCampo, contesto, documentiPresenti)
            .Where(e => RegoleScadenza.Contains(e.ConfrontoId))
            .ToDictionary(e => e.ConfrontoId, e => e.Esito);

        if (DocScadutoSpeciali.Contains(nomeFascicolo))
        {
            Assert.Equal("violato", esiti.GetValueOrDefault("documento-identita-scaduto", "assente"));
            var altriViolati = esiti.Where(kv => kv.Key != "documento-identita-scaduto" && kv.Value == "violato").Select(kv => kv.Key).ToList();
            Assert.True(altriViolati.Count == 0,
                $"{nomeFascicolo} (10-doc-scaduto): solo documento-identita-scaduto deve violare — trovati anche {string.Join(", ", altriViolati)}, la causa del blocco non è più unica.");
        }
        else
        {
            var violati = esiti.Where(kv => kv.Value == "violato").Select(kv => kv.Key).ToList();
            Assert.True(violati.Count == 0,
                $"{nomeFascicolo}: {string.Join(", ", violati)} bloccherebbe a torto un fascicolo che non testa la scadenza documenti — verificare data_istruttoria in fascicolo.json.");
        }
    }

    // pensionato -> pensionato-inps, statale -> dipendente-pubblico, privato -> dipendente-privato —
    // stessa mappa di Program.cs (App.IstruttoriaDemoWeb)/Punto3ObbligoAssicurativoCorpusTests, duplicata
    // qui per lo stesso motivo (non condivisa fra progetti Tools/host). Necessaria da quando i confronti
    // di scadenza sono guardati per variante (applica_per_variante) — un hardcode a "dipendente-privato"
    // (come prima di questa correzione) avrebbe reso ogni comunicazione-cedibilita-*/allegato-b1-*
    // sempre "ok" per guardia, mai davvero esercitato dal test su pensionato/statale.
    private static readonly IReadOnlyDictionary<string, string> MappaVariantiLegacy = new Dictionary<string, string>
    {
        ["pensionato"] = "pensionato-inps", ["statale"] = "dipendente-pubblico", ["privato"] = "dipendente-privato",
    };

    private static PraticaGenerica CostruisciPraticaMinima(string cartellaFascicolo)
    {
        var fascicoloJson = LeggiJson(Path.Combine(cartellaFascicolo, "fascicolo.json"));
        var dataIstruttoria = DateOnly.ParseExact(fascicoloJson.GetProperty("data_istruttoria").GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        var platea = fascicoloJson.GetProperty("platea").GetString()!;
        var variante = MappaVariantiLegacy.GetValueOrDefault(platea, platea);

        var documenti = new List<DocumentoGenerico>();

        var identita = LeggiGroundTruth(Path.Combine(cartellaFascicolo, "DocumentoIdentita.gt.json"));
        documenti.Add(new DocumentoGenerico("documento-identita", "documento-identita", "DocumentoIdentita.pdf", "pdf",
            CampiDa(identita, "documento-identita", ["DataScadenza"])));

        // Punto 3 (31 agosto 2026): campi qualificati per documento (DataEmissioneComunicazione/
        // ValiditaGiorniComunicazione vs DataEmissioneAllegatoB1/ValiditaGiorniAllegatoB1) dopo la
        // correzione del nome condiviso — vedi cqs.yaml per il difetto trovato dal vivo.
        foreach (var (nomeFile, tipoDocumentoId, campiAttesi) in new[]
                 {
                     ("ComunicazioneCedibilitaInps.gt.json", "comunicazione-cedibilita-inps", new[] { "DataEmissioneComunicazione", "ValiditaGiorniComunicazione" }),
                     ("AllegatoB1Noipa.gt.json", "allegato-b1-noipa", new[] { "DataEmissioneAllegatoB1", "ValiditaGiorniAllegatoB1" }),
                 })
        {
            var percorso = Path.Combine(cartellaFascicolo, nomeFile);
            if (!File.Exists(percorso))
                continue;
            var gt = LeggiGroundTruth(percorso);
            documenti.Add(new DocumentoGenerico(tipoDocumentoId, tipoDocumentoId, nomeFile.Replace(".gt.json", ".pdf"), "pdf",
                CampiDa(gt, tipoDocumentoId, campiAttesi)));
        }

        return new PraticaGenerica("corpus-punto2-test", "corpus-punto2-tenant", "cqs", variante, documenti, dataIstruttoria);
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

    private static JsonElement LeggiJson(string percorso)
    {
        using var stream = File.OpenRead(percorso);
        using var documento = JsonDocument.Parse(stream);
        return documento.RootElement.Clone();
    }
}
