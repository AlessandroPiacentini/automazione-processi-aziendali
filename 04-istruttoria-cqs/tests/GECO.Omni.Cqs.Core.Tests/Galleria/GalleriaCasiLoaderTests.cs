using GECO.Omni.Cqs;
using GECO.Omni.Cqs.Core;
using Xunit;

namespace GECO.Omni.Cqs.Core.Tests;

/// <summary>
/// Task <c>cqs-task-consolidamento-dataset.md</c>: <see cref="GalleriaCasiLoader"/> legge ora il
/// manifest del corpus realistico (25 fascicoli, documenti in forma reale), non più la vecchia
/// galleria testuale a 8 casi (<c>data/cqs-demo/casi/</c>, ritirata). Copre solo le responsabilità
/// del loader — parsing del manifest, selezione della resa per documento, caricamento binario e
/// popolamento dello store: la completezza documentale sul corpus è già coperta da
/// <c>CompletenessCheckerCorpusRealisticoTests</c> (Cqs.Core.Tests/Completezza), niente duplicazione
/// qui. Deterministico, nessuna chiave/chiamata LLM.
/// </summary>
public class GalleriaCasiLoaderTests
{
    private const string TenantId = "tenant-corpus-realistico-test";

    private static readonly string RepoRoot = TrovaRepoRoot();

    private static GalleriaCasiLoader CreaLoader() => new(new GalleriaCasiOptions
    {
        PercorsoManifest = Path.Combine(RepoRoot, "data", "cqs-demo", "corpus", "realistico", "cqs-corpus", "manifest.json"),
    });

    [Fact]
    public async Task Il_manifest_elenca_esattamente_i_25_fascicoli_del_corpus()
    {
        var fascicoli = await CreaLoader().CaricaManifestAsync();

        Assert.Equal(25, fascicoli.Count);
        Assert.All(fascicoli, f => Assert.False(string.IsNullOrWhiteSpace(f.Id)));
        Assert.Equal(fascicoli.Select(f => f.Id).Distinct().Count(), fascicoli.Count); // Id univoci.
    }

    [Theory]
    [InlineData("01-pensionato-pulito-mezzetta")]
    [InlineData("04-pensionato-quota-satura-amato")]
    [InlineData("05-pensionato-incoerenza-cu-busta-gremese")]
    [InlineData("06-pensionato-doc-mancante-borsellino")]
    [InlineData("07-pensionato-bassa-qualita-lupo")]
    [InlineData("08-statale-pulito-pacillo")]
    [InlineData("15-privato-pulito-soderini")]
    [InlineData("22-privato-incoerenza-datore-mazzanti")]
    [InlineData("23-privato-incoerenza-qualifica-rubbia")]
    [InlineData("24-privato-incoerenza-anzianita-tfr-franzese")]
    [InlineData("25-privato-pep-ostinelli")]
    public async Task Ogni_fascicolo_carica_una_pratica_completa_con_contenuto_binario(string fascicoloId)
    {
        var loader = CreaLoader();
        var fascicoli = await loader.CaricaManifestAsync();
        var caso = fascicoli.Single(f => f.Id == fascicoloId);

        var fascicolo = await loader.CaricaFascicoloAsync(fascicoloId, TenantId);

        Assert.Equal(caso.PraticaIdSuggerito, fascicolo.Pratica.Id);
        Assert.Equal(TenantId, fascicolo.Pratica.TenantId);
        Assert.Equal(caso.Platea, fascicolo.Pratica.Platea);
        Assert.Equal(caso.Documenti.Count, fascicolo.Pratica.Documenti.Count);
        Assert.Equal(caso.Documenti.Count, fascicolo.ContenutiDocumenti.Count);
        // Contenuto binario reale (PDF/JPEG), non testo: non vuoto e non un frammento di testo
        // leggibile per intero — la sola cosa verificabile qui senza duplicare l'estrazione.
        Assert.All(fascicolo.ContenutiDocumenti.Values, bytes => Assert.NotEmpty(bytes));
    }

    [Fact]
    public async Task Caricare_e_salvare_popola_lo_store_pratiche_con_i_byte_esatti_del_file_su_disco()
    {
        var loader = CreaLoader();
        var store = new InMemoryPraticaStore();

        var pratica = await loader.CaricaESalvaFascicoloAsync("01-pensionato-pulito-mezzetta", TenantId, store);

        var recuperata = await store.GetAsync(TenantId, pratica.Id);
        Assert.NotNull(recuperata);
        Assert.Equal(pratica.Documenti.Count, recuperata!.Documenti.Count);

        var documento = recuperata.Documenti.Single(d => d.Tipo == TipoDocumento.DocumentoIdentita);
        await using var contenuto = await store.GetDocumentContentAsync(TenantId, documento.Id);
        Assert.NotNull(contenuto);

        using var buffer = new MemoryStream();
        await contenuto!.CopyToAsync(buffer);
        var atteso = await File.ReadAllBytesAsync(Path.Combine(
            RepoRoot, "data", "cqs-demo", "corpus", "realistico", "cqs-corpus",
            "01-pensionato-pulito-mezzetta", documento.NomeFile));
        Assert.Equal(atteso, buffer.ToArray());
    }

    /// <summary>
    /// Criterio di selezione della resa (scelta esplicita del task, non del loader): .pdf di default,
    /// .foto.jpg SOLO per il documento degrada_forte del fascicolo bassa-qualita — è l'unico punto del
    /// corpus pensato per esercitare il gate qualità. Tutti gli altri documenti restano su .pdf, anche
    /// nello stesso fascicolo bassa-qualita.
    /// </summary>
    [Fact]
    public async Task Fascicolo_bassa_qualita_usa_la_foto_degradata_solo_per_il_documento_marcato_degrada_forte()
    {
        var fascicolo = (await CreaLoader().CaricaManifestAsync()).Single(f => f.Id == "07-pensionato-bassa-qualita-lupo");

        var documentoDegradato = fascicolo.Documenti.Single(d => d.Tipo == TipoDocumento.ObisM);
        Assert.EndsWith(".foto.jpg", documentoDegradato.File, StringComparison.Ordinal);
        Assert.Equal("jpg", documentoDegradato.FormatoSorgente);

        var altriDocumenti = fascicolo.Documenti.Where(d => d.Tipo != TipoDocumento.ObisM);
        Assert.NotEmpty(altriDocumenti);
        Assert.All(altriDocumenti, d =>
        {
            Assert.EndsWith(".pdf", d.File, StringComparison.Ordinal);
            Assert.Equal("pdf", d.FormatoSorgente);
        });
    }

    [Theory]
    [InlineData("01-pensionato-pulito-mezzetta")]
    [InlineData("08-statale-pulito-pacillo")]
    [InlineData("15-privato-pulito-soderini")]
    [InlineData("04-pensionato-quota-satura-amato")]
    [InlineData("25-privato-pep-ostinelli")]
    public async Task Fascicoli_non_bassa_qualita_usano_sempre_la_resa_pulita(string fascicoloId)
    {
        var fascicolo = (await CreaLoader().CaricaManifestAsync()).Single(f => f.Id == fascicoloId);

        Assert.All(fascicolo.Documenti, d => Assert.EndsWith(".pdf", d.File, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Fascicolo_pep_matcha_la_lista_pep_reale_per_nominativo_e_codice_fiscale()
    {
        var fascicolo = (await CreaLoader().CaricaManifestAsync()).Single(f => f.Id == "25-privato-pep-ostinelli");
        var servizio = new PepListAmlScreeningService(new AmlScreeningOptions
        {
            PercorsoLista = Path.Combine(RepoRoot, "data", "cqs-demo", "liste", "pep-test.json"),
        });

        var risultato = await servizio.VerificaAsync(fascicolo.PraticaIdSuggerito, fascicolo.Titolare);

        Assert.True(risultato.Match);
        Assert.Equal(LivelloRischio.Alto, risultato.Livello);
    }

    [Fact]
    public async Task Fascicolo_pulito_non_matcha_la_lista_pep_reale()
    {
        var fascicolo = (await CreaLoader().CaricaManifestAsync()).Single(f => f.Id == "01-pensionato-pulito-mezzetta");
        var servizio = new PepListAmlScreeningService(new AmlScreeningOptions
        {
            PercorsoLista = Path.Combine(RepoRoot, "data", "cqs-demo", "liste", "pep-test.json"),
        });

        var risultato = await servizio.VerificaAsync(fascicolo.PraticaIdSuggerito, fascicolo.Titolare);

        Assert.False(risultato.Match);
    }

    [Fact]
    public async Task Fascicolo_inesistente_lancia_eccezione_di_dominio_esplicita()
    {
        await Assert.ThrowsAsync<CqsDomainException>(() => CreaLoader().CaricaFascicoloAsync("non-esiste", TenantId));
    }

    private static string TrovaRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "data", "cqs-demo", "corpus", "realistico", "cqs-corpus", "manifest.json")))
            dir = dir.Parent;
        return dir?.FullName
            ?? throw new InvalidOperationException("Impossibile trovare la radice del repo (data/cqs-demo/corpus/realistico/cqs-corpus/manifest.json) risalendo da AppContext.BaseDirectory.");
    }
}
