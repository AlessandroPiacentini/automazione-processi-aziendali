using GECO.Omni.Istruttoria;
using GECO.Omni.Istruttoria.Core.Motori;
using Xunit;

namespace GECO.Omni.Cqs.Parita.Tests;

/// <summary>
/// Fase 5, criterio di accettazione: su un PDF con testo nativo, almeno il 90% dei campi obbligatori
/// ha un riquadro. Usa un fascicolo reale del corpus (nessuna chiamata LLM: i valori sono la ground
/// truth, esattamente ciò che un estrattore perfetto produrrebbe — stesso principio "estrattore stub"
/// di Fase 3) e verifica che <see cref="PdfPigRiquadroLocator"/> li localizzi davvero nel PDF vero.
/// </summary>
public class RiquadroLocatorCorpusTests
{
    private static readonly Lazy<DefinizioneFascicolo> Cqs = new(() => DefinizioniDiRepo.Carica("cqs").Definizione!);

    [Theory]
    [InlineData("01-pensionato-pulito-mezzetta", "ObisM", "obis-m")]
    [InlineData("15-privato-pulito-soderini", "CertificatoStipendioQuotaCedibile", "certificato-stipendio-quota-cedibile")]
    [InlineData("08-statale-pulito-pacillo", "AllegatoB1Noipa", "allegato-b1-noipa")]
    public void Almeno_novanta_per_cento_dei_campi_obbligatori_ha_riquadro(string fascicoloId, string tipoDocumento, string documentoIdGenerico)
    {
        var cartella = RepoRoot.Combina("data", "cqs-demo", "corpus", "realistico", "cqs-corpus", fascicoloId);
        var pdf = File.ReadAllBytes(Path.Combine(cartella, $"{tipoDocumento}.pdf"));
        var valori = GroundTruth.Leggi(cartella, tipoDocumento);

        var schema = new DefinizioneSchemaProvider(Cqs.Value);
        var campiObbligatori = schema.CampiPer(documentoIdGenerico).Where(c => c.Obbligatorio).ToList();
        Assert.NotEmpty(campiObbligatori);

        var locator = new PdfPigRiquadroLocator();
        var conRiquadro = 0;
        var totale = 0;
        var falliti = new List<string>();

        foreach (var campo in campiObbligatori)
        {
            var valore = valori.GetValueOrDefault(campo.Nome);
            if (valore is null)
                continue; // un campo obbligatorio ma assente nella ground truth di questo specifico fascicolo non è un caso da contare qui.

            totale++;
            if (locator.Localizza(pdf, valore).Riquadro is not null)
                conRiquadro++;
            else
                falliti.Add($"{campo.Nome}='{valore}'");
        }

        Assert.True(totale > 0, "Nessun campo obbligatorio con valore in ground truth trovato.");
        var percentuale = (double)conRiquadro / totale;
        Assert.True(percentuale >= 0.9, $"Solo {conRiquadro}/{totale} ({percentuale:P0}) campi obbligatori hanno un riquadro, atteso ≥90%. Falliti: {string.Join(", ", falliti)}");
    }

    /// <summary>
    /// F2.6, "nuovo test sul corpus" (07-roadmap-work-package.md): prova diretta della localizzazione
    /// ancorata (docs/architettura/architettura.md §5) su documenti reali del corpus — non con un LLM (la
    /// ground truth non porta "testo_originale"/"pagina" dichiarati da un modello, solo il valore),
    /// ma scoprendo la vera pagina di ogni campo con la ricerca esistente (senza pagina suggerita) e
    /// verificando che, quando quella stessa pagina è indicata come "suggerita", la ricerca ancorata la
    /// trovi lì con il metodo migliore (<c>testo-originale-pagina</c>) — non solo "un riquadro", il
    /// metodo giusto. Una pagina ERRATA suggerita (fascicolo diverso, quasi certamente un'altra pagina)
    /// deve invece ricadere sulla ricerca nell'intero documento, mai fallire.
    /// </summary>
    [Theory]
    [InlineData("01-pensionato-pulito-mezzetta", "ObisM", "obis-m")]
    [InlineData("15-privato-pulito-soderini", "CertificatoStipendioQuotaCedibile", "certificato-stipendio-quota-cedibile")]
    [InlineData("08-statale-pulito-pacillo", "AllegatoB1Noipa", "allegato-b1-noipa")]
    public void Localizzazione_ancorata_trova_col_metodo_migliore_quando_la_pagina_suggerita_e_giusta(string fascicoloId, string tipoDocumento, string documentoIdGenerico)
    {
        var cartella = RepoRoot.Combina("data", "cqs-demo", "corpus", "realistico", "cqs-corpus", fascicoloId);
        var pdf = File.ReadAllBytes(Path.Combine(cartella, $"{tipoDocumento}.pdf"));
        var valori = GroundTruth.Leggi(cartella, tipoDocumento);

        var schema = new DefinizioneSchemaProvider(Cqs.Value);
        var campiObbligatori = schema.CampiPer(documentoIdGenerico).Where(c => c.Obbligatorio).ToList();
        var locator = new PdfPigRiquadroLocator();

        var verificati = 0;
        foreach (var campo in campiObbligatori)
        {
            var valore = valori.GetValueOrDefault(campo.Nome);
            if (valore is null)
                continue;

            var senzaPagina = locator.Localizza(pdf, valore);
            if (senzaPagina.Riquadro is not { } trovato)
                continue; // già escluso dal criterio ≥90% sopra — qui serve solo una pagina vera da cui partire.

            var conPaginaGiusta = locator.Localizza(pdf, valore, paginaSuggerita: trovato.Pagina);
            Assert.NotNull(conPaginaGiusta.Riquadro);
            Assert.Equal(MetodoLocalizzazioneValori.TestoOriginalePagina, conPaginaGiusta.Metodo);
            Assert.Equal(trovato.Pagina, conPaginaGiusta.Riquadro!.Pagina);
            verificati++;

            var conPaginaSbagliata = locator.Localizza(pdf, valore, paginaSuggerita: 9999);
            Assert.NotNull(conPaginaSbagliata.Riquadro);
            Assert.Equal(MetodoLocalizzazioneValori.ValoreDocumento, conPaginaSbagliata.Metodo);
        }

        Assert.True(verificati > 0, "Nessun campo con riquadro trovato da cui partire per verificare la localizzazione ancorata.");
    }

    [Fact]
    public void Su_una_foto_scansionata_lassenza_di_riquadro_non_genera_errore()
    {
        // D4: una "scansione" qui è semplicemente un file che non è un PDF con testo nativo (una
        // foto JPEG) — il locatore deve degradare a null, mai lanciare.
        var percorso = RepoRoot.Combina("data", "cqs-demo", "corpus", "realistico", "cqs-corpus",
            "07-pensionato-bassa-qualita-lupo", "PolizzaVitaImpiego.foto.jpg");
        var bytes = File.ReadAllBytes(percorso);

        var locator = new PdfPigRiquadroLocator();
        var esito = locator.Localizza(bytes, "qualunque valore");

        Assert.Null(esito.Riquadro);
        Assert.Equal(MetodoLocalizzazioneValori.NonTrovato, esito.Metodo);
    }
}
