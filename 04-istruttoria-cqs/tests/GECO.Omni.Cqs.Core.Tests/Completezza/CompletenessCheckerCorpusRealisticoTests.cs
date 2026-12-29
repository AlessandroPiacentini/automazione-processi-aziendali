using System.Text.Json;
using System.Text.Json.Serialization;
using GECO.Omni.Cqs;
using GECO.Omni.Cqs.Core;
using Xunit;

namespace GECO.Omni.Cqs.Core.Tests.Completezza;

/// <summary>
/// R5 Parte B — criterio di accettazione:
/// "sui fascicoli doc-mancante del corpus l'esito deve essere 'incompleto' con la CU elencata".
/// Deterministico (nessuna chiave, nessuna chiamata LLM — <see cref="CompletenessChecker"/> non ha
/// dipendenze da un LLM): legge <c>manifest.json</c> del corpus realistico
/// (<c>data/cqs-demo/corpus/realistico/cqs-corpus/</c>, R6) e verifica solo i TIPI di documento
/// presenti per fascicolo — non serve estrazione reale, la completezza ragiona su quali documenti ci
/// sono, non sul loro contenuto.
/// </summary>
public class CompletenessCheckerCorpusRealisticoTests
{
    private sealed record ManifestDocumentoVoce([property: JsonPropertyName("tipo")] string Tipo);
    private sealed record ManifestFascicolo(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("platea")] string Platea,
        [property: JsonPropertyName("variante")] string Variante,
        [property: JsonPropertyName("documenti")] IReadOnlyList<ManifestDocumentoVoce> Documenti);
    private sealed record Manifest([property: JsonPropertyName("fascicoli")] IReadOnlyList<ManifestFascicolo> Fascicoli);

    private static readonly CompletenessChecker Checker = new();

    private static Manifest LeggiManifest()
    {
        var path = Path.Combine(TrovaRepoRoot(), "data", "cqs-demo", "corpus", "realistico", "cqs-corpus", "manifest.json");
        var json = File.ReadAllText(path);
        return JsonSerializer.Deserialize<Manifest>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidOperationException($"{path} vuoto o non deserializzabile.");
    }

    private static Platea PlateaDa(string valore) => valore switch
    {
        "pensionato" => GECO.Omni.Cqs.Platea.PensionatoInps,
        "statale" => GECO.Omni.Cqs.Platea.DipendentePubblicoNoiPA,
        "privato" => GECO.Omni.Cqs.Platea.DipendentePrivato,
        _ => throw new ArgumentOutOfRangeException(nameof(valore), valore, "Platea sconosciuta nel manifest del corpus realistico."),
    };

    private static Pratica CostruisciPratica(ManifestFascicolo fascicolo)
    {
        var documenti = fascicolo.Documenti
            .Select((d, i) => new DocumentoPratica(
                $"doc-{i}", Enum.Parse<TipoDocumento>(d.Tipo), $"{d.Tipo}.pdf", "pdf", []))
            .ToList();
        return new Pratica(fascicolo.Id, "tenant-test-corpus-realistico", PlateaDa(fascicolo.Platea), documenti);
    }

    public static IEnumerable<object[]> FascicoliDocMancante() =>
        LeggiManifest().Fascicoli.Where(f => f.Variante == "doc-mancante").Select(f => new object[] { f.Id });

    [Theory]
    [MemberData(nameof(FascicoliDocMancante))]
    public void Fascicolo_doc_mancante_e_incompleto_con_la_cu_tra_i_mancanti(string fascicoloId)
    {
        var manifest = LeggiManifest();
        var fascicolo = manifest.Fascicoli.Single(f => f.Id == fascicoloId);
        var pratica = CostruisciPratica(fascicolo);

        var risultato = Checker.Verifica(pratica);

        Assert.False(risultato.Completa);
        Assert.Contains(TipoDocumento.CertificazioneUnica, risultato.Mancanti);
        Assert.Contains(fascicolo.Id, risultato.RichiestaIntegrazioneTesto);
        Assert.Contains("Certificazione Unica (CU)", risultato.RichiestaIntegrazioneTesto);
    }

    [Fact]
    public void Il_corpus_realistico_ha_esattamente_tre_fascicoli_doc_mancante()
    {
        // Sanity check sul corpus stesso: se questo numero cambia, la Theory sopra lo segue
        // automaticamente (MemberData), ma un cambio silenzioso da 3 a un altro numero merita
        // un'occhiata — non è solo "un test in più o in meno".
        Assert.Equal(3, FascicoliDocMancante().Count());
    }

    [Theory]
    [InlineData("01-pensionato-pulito-mezzetta")]
    [InlineData("08-statale-pulito-pacillo")]
    [InlineData("15-privato-pulito-soderini")]
    public void Fascicolo_pulito_con_tutti_i_documenti_e_completo(string fascicoloId)
    {
        // Verifica incrociata nella direzione opposta: i fascicoli "puliti" del corpus realistico
        // (nucleo reddituale + tutti e 4 i documenti a valle) devono risultare completi sotto la
        // checklist aggiornata — se non lo fossero, vorrebbe dire che la checklist e il corpus (che
        // condividono la stessa idea di "pratica pronta per la delibera") si sono disallineati.
        var manifest = LeggiManifest();
        var fascicolo = manifest.Fascicoli.Single(f => f.Id == fascicoloId);
        var pratica = CostruisciPratica(fascicolo);

        var risultato = Checker.Verifica(pratica);

        Assert.True(risultato.Completa);
        Assert.Empty(risultato.Mancanti);
    }

    private static string TrovaRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "GECO.Omni.Cqs.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? Directory.GetCurrentDirectory();
    }
}
