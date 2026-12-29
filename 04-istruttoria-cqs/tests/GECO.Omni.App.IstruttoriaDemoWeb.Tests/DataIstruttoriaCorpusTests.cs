using System.Globalization;
using System.Text.Json;
using Xunit;

namespace GECO.Omni.App.IstruttoriaDemoWeb.Tests;

/// <summary>
/// Punto 2:
/// ogni <c>data_istruttoria</c> dichiarata in <c>fascicolo.json</c> (galleria) deve stare almeno
/// <see cref="MargineGiorni"/> giorni dentro ogni finestra di validità dei documenti del suo fascicolo
/// (DocumentoIdentita, e ComunicazioneCedibilitaInps/AllegatoB1Noipa quando presenti) — una scelta al
/// bordo (come "Cabrini scaduto di un solo giorno") è la stessa classe di fragilità silenziosa della
/// soglia TFR (D1.3): se una modifica futura al corpus stringe una finestra, questo test deve fallire,
/// non lasciare un fascicolo silenziosamente fragile fino al prossimo rigiro del gate.
///
/// Eccezione voluta e verificata: i 3 fascicoli di 10-doc-scaduto devono avere il documento d'identità
/// SCADUTO (oltre il margine, non solo "dopo") e — quando presente — la comunicazione di cedibilità/
/// allegato B1 VALIDA (dentro la finestra col margine): un'unica causa di blocco, non due, così l'esito
/// non dipende dall'ordine di dichiarazione dei confronti in cqs.yaml.
/// </summary>
public sealed class DataIstruttoriaCorpusTests
{
    private const int MargineGiorni = 10;

    private static readonly HashSet<string> DocScadutoSpeciali =
    [
        "291-pensionato-doc-scaduto-cerquiglini",
        "286-statale-doc-scaduto-morellato",
        "285-privato-doc-scaduto-ferrucci",
    ];

    [Theory]
    [MemberData(nameof(CartelleFascicoli))]
    public void Ogni_data_istruttoria_dichiarata_rispetta_il_margine_su_tutte_le_finestre_del_suo_fascicolo(string cartellaFascicolo)
    {
        var nomeFascicolo = Path.GetFileName(cartellaFascicolo);
        var fascicoloJson = LeggiJson(Path.Combine(cartellaFascicolo, "fascicolo.json"));
        var dataIstruttoria = DateOnly.ParseExact(fascicoloJson.GetProperty("data_istruttoria").GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture);

        var percorsoIdentita = Path.Combine(cartellaFascicolo, "DocumentoIdentita.gt.json");
        Assert.True(File.Exists(percorsoIdentita), $"{nomeFascicolo}: DocumentoIdentita.gt.json assente — ogni fascicolo del corpus ne ha uno.");
        var identita = LeggiJson(percorsoIdentita);
        var rilascio = DateOnly.ParseExact(identita.GetProperty("DataRilascio").GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        var scadenzaIdentita = DateOnly.ParseExact(identita.GetProperty("DataScadenza").GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture);

        // Punto 3 (31 agosto 2026): campi qualificati per documento — DataEmissione/ValiditaGiorni erano
        // condivisi per errore fra i due documenti (vedi cqs.yaml per il difetto trovato dal vivo).
        (DateOnly Emissione, DateOnly Scadenza)? finestraComunicazione = null;
        foreach (var (nomeFile, campoEmissione, campoValidita) in new[]
                 {
                     ("ComunicazioneCedibilitaInps.gt.json", "DataEmissioneComunicazione", "ValiditaGiorniComunicazione"),
                     ("AllegatoB1Noipa.gt.json", "DataEmissioneAllegatoB1", "ValiditaGiorniAllegatoB1"),
                 })
        {
            var percorso = Path.Combine(cartellaFascicolo, nomeFile);
            if (!File.Exists(percorso))
                continue;
            var doc = LeggiJson(percorso);
            if (!doc.TryGetProperty(campoEmissione, out var emissioneProp) || !doc.TryGetProperty(campoValidita, out var validitaProp))
                continue;
            var emissione = DateOnly.ParseExact(emissioneProp.GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            finestraComunicazione = (emissione, emissione.AddDays(validitaProp.GetInt32()));
        }

        if (DocScadutoSpeciali.Contains(nomeFascicolo))
        {
            Assert.True(dataIstruttoria > scadenzaIdentita.AddDays(MargineGiorni),
                $"{nomeFascicolo} (10-doc-scaduto): DataIstruttoria ({dataIstruttoria}) deve stare oltre {MargineGiorni} giorni dopo la scadenza del documento d'identità ({scadenzaIdentita}) — è la causa di blocco voluta di questo caso.");

            if (finestraComunicazione is { } f)
            {
                Assert.True(dataIstruttoria >= f.Emissione.AddDays(MargineGiorni) && dataIstruttoria <= f.Scadenza.AddDays(-MargineGiorni),
                    $"{nomeFascicolo} (10-doc-scaduto): DataIstruttoria ({dataIstruttoria}) deve restare VALIDA per la comunicazione/allegato (finestra {f.Emissione}-{f.Scadenza}, margine {MargineGiorni}gg) — un'unica causa di blocco (l'identità), non due.");
            }
            return;
        }

        AssertDentroConMargine(nomeFascicolo, "DocumentoIdentita", dataIstruttoria, rilascio, scadenzaIdentita);
        if (finestraComunicazione is { } finestra)
            AssertDentroConMargine(nomeFascicolo, "ComunicazioneCedibilita/AllegatoB1", dataIstruttoria, finestra.Emissione, finestra.Scadenza);
    }

    private static void AssertDentroConMargine(string fascicolo, string documento, DateOnly data, DateOnly inizio, DateOnly fine)
    {
        var giorniDaInizio = data.DayNumber - inizio.DayNumber;
        var giorniAFine = fine.DayNumber - data.DayNumber;
        Assert.True(giorniDaInizio >= MargineGiorni && giorniAFine >= MargineGiorni,
            $"{fascicolo}: DataIstruttoria ({data}) troppo vicina al bordo della finestra di {documento} ({inizio}-{fine}) — {giorniDaInizio}gg dall'inizio, {giorniAFine}gg dalla fine, richiesti almeno {MargineGiorni}.");
    }

    public static IEnumerable<object[]> CartelleFascicoli()
    {
        foreach (var percorso in Directory.GetFiles(RepoRoot(), "fascicolo.json", SearchOption.AllDirectories))
        {
            if (percorso.Contains($"{Path.DirectorySeparatorChar}demo_per_caso{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
                yield return [Path.GetDirectoryName(percorso)!];
        }
    }

    private static JsonElement LeggiJson(string percorso)
    {
        using var stream = File.OpenRead(percorso);
        using var documento = JsonDocument.Parse(stream);
        return documento.RootElement.Clone();
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "rubrics")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Impossibile trovare la radice del repo.");
    }
}
