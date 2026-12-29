using GECO.Omni.Istruttoria;
using GECO.Omni.Istruttoria.Tools;
using System.Text.Json;
using Xunit;

namespace GECO.Omni.Cqs.Motore.Tests;

/// <summary>
/// Punto Policy Cliente, `campi[].obbligatorio` —
/// guardiano di processo, non solo il fix dei tre campi che lo ha reso necessario. Un rename di campo
/// (`NettoMensile` → `NettoMensileCertificato`, 28 agosto) e l'aggiunta di due campi obbligatori
/// (`CoperturaVita`/`CoperturaImpiego`, 31 agosto) sono passati entrambi senza che le fixture di
/// ground truth (`data/demo_per_caso/*.gt.json`) venissero aggiornate — scoperto solo da una misura
/// fatta per un altro scopo (se attivare il rilevatore di campi obbligatori mancanti), non da un test.
///
/// <para>
/// Questo test chiude quella falla di processo: per ogni documento CQS che compare almeno una volta
/// nel corpus, ogni suo campo `obbligatorio: true` (sullo schema RISOLTO del prodotto, dopo
/// `usa:`+`solo_campi` — non sul catalogo grezzo, che includerebbe campi che CQS non seleziona nemmeno,
/// es. <c>EstrattoConto.NettoMensile</c>) deve comparire valorizzato in ALMENO UNA fixture. Avrebbe
/// fallito il 28 al rename e il 31 mattina all'aggiunta dei due booleani — è esattamente il tipo di
/// deriva che questo test esiste per intercettare, prima che qualcuno la trovi per caso.
/// </para>
///
/// <para>
/// Deliberatamente scoperto SOLO sui documenti presenti nel corpus almeno una volta:
/// <c>cedolino-pensione</c>/<c>contratto-piano-ammortamento</c>/<c>visura-sic-crif</c>/
/// <c>conteggio-estintivo</c> non hanno mai una fixture in questo corpus (scenario-specifico, non
/// pensato per coprire ogni tipo di documento) — non è la stessa classe di difetto, e trattarlo come
/// tale produrrebbe un falso positivo strutturale, non un segnale reale.
/// </para>
/// </summary>
public sealed class CampiObbligatoriNelCorpusTests
{
    private static readonly Lazy<DefinizioneFascicolo> Definizione = new(DefinizioniDiRepoTools.Cqs);

    private static string KebabAPascal(string kebab) =>
        string.Concat(kebab.Split('-', StringSplitOptions.RemoveEmptyEntries).Select(p => char.ToUpperInvariant(p[0]) + p[1..]));

    public static IEnumerable<object[]> CampiObbligatoriPerDocumento()
    {
        foreach (var documento in Definizione.Value.Documenti)
        foreach (var campo in documento.Campi.Where(c => c.Obbligatorio))
            yield return [documento.Id, KebabAPascal(documento.Id), campo.Nome];
    }

    [Theory]
    [MemberData(nameof(CampiObbligatoriPerDocumento))]
    public void Ogni_campo_obbligatorio_compare_in_almeno_una_fixture_del_documento(string documentoId, string nomeFilePascal, string campoNome)
    {
        var radice = RepoRootTools.Combina("data", "demo_per_caso");
        var occorrenze = 0;
        var presente = false;

        foreach (var categoria in Directory.GetDirectories(radice))
        foreach (var fascicolo in Directory.GetDirectories(categoria))
        {
            var percorso = Path.Combine(fascicolo, $"{nomeFilePascal}.gt.json");
            if (!File.Exists(percorso))
                continue;

            occorrenze++;
            using var doc = JsonDocument.Parse(File.ReadAllText(percorso));
            if (doc.RootElement.TryGetProperty(campoNome, out var valore)
                && valore.ValueKind != JsonValueKind.Null
                && (valore.ValueKind != JsonValueKind.String || valore.GetString()?.Trim().Length > 0))
            {
                presente = true;
                break;
            }
        }

        // Un documento senza NESSUNA fixture nel corpus (cedolino-pensione e affini, vedi doc-comment
        // di classe) non è verificabile qui — non è un fallimento di questo test, è fuori dal suo scopo.
        if (occorrenze == 0)
            return;

        Assert.True(presente,
            $"'{campoNome}' su '{documentoId}' ({nomeFilePascal}.gt.json) è dichiarato obbligatorio ma non compare valorizzato in NESSUNA delle {occorrenze} fixture del corpus che hanno questo documento — rename o aggiunta di campo non propagati alle fixture di ground truth?");
    }
}
