using System.Text.Json;
using GECO.Omni.App.IstruttoriaDemoWeb.Demo;
using GECO.Omni.Istruttoria;
using GECO.Omni.Istruttoria.Core.Definizioni;
using GECO.Omni.Istruttoria.Core.Esito;
using GECO.Omni.Istruttoria.Core.Orchestrazione;
using Xunit;

namespace GECO.Omni.App.IstruttoriaDemoWeb.Tests;

/// <summary>
/// F2.5, criterio 1: «corpus di 43 fascicoli con estrattore da ground truth (senza LLM): esiti =
/// esiti-attesi.json, eccetto 07-* (documentato come rotto) — test automatico non-Integration».
/// Stessa tecnica e stesso ambito dichiarato di <see cref="DerivatoreEsitoParitaTests"/> (F2.4) — qui
/// però il corpus attraversa <see cref="OrchestratoreIstruttoria"/> per intero (classificazione saltata,
/// <c>IngressoDocumento.DocumentoId</c> già risolto — stessa scelta del corpus, nome file sempre
/// combaciante), non uno stato assemblato a mano: prova che l'orchestratore, non solo il derivatore, dà
/// lo stesso esito della logica attuale.
/// </summary>
public class OrchestratoreIstruttoriaParitaTests
{
    private static readonly HashSet<string> CasiEsclusi = ["16-pep", "07-incoerenza-qualifica", "15-bassa-qualita"];
    private static readonly HashSet<string> FascicoliConDifferenzaDichiarata = ["289-pensionato-doppio-quinto-aporti"];

    private static readonly Lazy<(DefinizioneFascicolo Definizione, PolicyClienteRisolta? Policy)> Cqs = new(() =>
    {
        var repoRoot = RepoRoot();
        var store = new FileSystemDefinizioneStore(
            Path.Combine(repoRoot, "data", "definizioni", "prodotti"), repoRoot,
            Path.Combine(repoRoot, "data", "definizioni", "comune", "documenti.yaml"),
            Path.Combine(repoRoot, "data", "policy"));
        var definizione = store.OttieniAsync("cqs").GetAwaiter().GetResult()
            ?? throw new InvalidOperationException("cqs.yaml non caricabile.");
        var policy = store.PolicyClienteAsync("cqs").GetAwaiter().GetResult();
        return (definizione, policy);
    });

    private static readonly Lazy<EsempiCatalogo> Catalogo = new(() =>
    {
        var mappaVarianti = new Dictionary<string, string> { ["pensionato"] = "pensionato-inps", ["statale"] = "dipendente-pubblico", ["privato"] = "dipendente-privato" };
        return new EsempiCatalogo(Cqs.Value.Definizione, "data/demo_per_caso", RepoRoot(), mappaVarianti);
    });

    public static IEnumerable<object[]> Fascicoli() =>
        Catalogo.Value.Ottieni()
            .Where(c => !CasiEsclusi.Contains(c.Id) && c.EsitoAtteso is not null)
            .SelectMany(c => c.Fascicoli.Select(f => (object[])[c.Id, f.Id]));

    [Theory]
    [MemberData(nameof(Fascicoli))]
    public async Task Lorchestratore_da_la_stessa_classe_dellesito_atteso(string casoId, string fascicoloId)
    {
        var caso = Catalogo.Value.Ottieni().First(c => c.Id == casoId);
        var fascicolo = caso.Fascicoli.First(f => f.Id == fascicoloId);
        var esitoAtteso = caso.EsitoAtteso!;
        var (definizione, policy) = Cqs.Value;

        var estrattore = new GroundTruthDefinizioneDocumentExtractor(definizione);
        var calcolatori = new Dictionary<string, GECO.Omni.Istruttoria.ICalcoloDominio>
        {
            ["GECO.Omni.Cqs.Core.QuotaCedibileCalcoloDominio, GECO.Omni.Cqs.Core"] =
                new GECO.Omni.Cqs.Core.QuotaCedibileCalcoloDominio(new GECO.Omni.Cqs.Core.QuotaCedibileCalculator()),
        };
        var orchestratore = new OrchestratoreIstruttoria(estrattore);

        // Il contenuto non è mai letto davvero (l'estrattore legge la ground truth): lo stream porta
        // solo la cartella del fascicolo, per evitare uno stato condiviso mutabile fra le estrazioni in
        // parallelo (l'orchestratore le esegue con Task.WhenAll — un campo sull'istanza dell'estrattore
        // sarebbe una race condition).
        var cartella = Path.GetDirectoryName(fascicolo.Documenti[0].PercorsoAssoluto)!;
        var documenti = fascicolo.Documenti
            .Select(d => new IngressoDocumento(d.DocumentoDefinitoId, d.NomeFile, () => new MemoryStream(System.Text.Encoding.UTF8.GetBytes(cartella))))
            .ToList();

        IstruttoriaConclusa? conclusa = null;
        await foreach (var evento in orchestratore.EseguiAsync(
            definizione, fascicolo.Id, "tenant-parita-f2.5", fascicolo.Variante, fascicolo.DataIstruttoria,
            documenti, policy, calcolatori, amlClienteId: null))
        {
            if (evento is IstruttoriaConclusa c)
                conclusa = c;
        }

        Assert.NotNull(conclusa);
        var esito = conclusa!.Esito;

        var clsAtteso = esitoAtteso.Tipo switch
        {
            "successo" => ClasseEsito.Verde,
            "integrazione" => ClasseEsito.Ambra,
            "gate-qualita" => ClasseEsito.Ambra,
            "aml-match" => ClasseEsito.Ambra,
            _ => ClasseEsito.Rosso,
        };

        if (FascicoliConDifferenzaDichiarata.Contains(fascicoloId))
        {
            Assert.False(clsAtteso == esito.Cls,
                $"{fascicoloId}: la differenza dichiarata (F2.4) non si riproduce più nell'orchestratore (ora {esito.Cls} == atteso {clsAtteso}) — toglierla dall'elenco.");
            return;
        }

        Assert.True(clsAtteso == esito.Cls,
            $"{fascicoloId} (caso {casoId}, atteso '{esitoAtteso.Tipo}' → {clsAtteso}): l'orchestratore ha dato {esito.Cls}/\"{esito.Title}\" — {esito.Reason}");
    }

    /// <summary>
    /// Estrattore da ground truth (mai una vera chiamata LLM) — stessa tecnica di
    /// <c>Cqs.Parita.Tests/GroundTruth.cs</c> e di <see cref="DerivatoreEsitoParitaTests"/> (F2.4), qui
    /// dietro <see cref="IDefinizioneDocumentExtractor"/> per essere chiamato dall'orchestratore stesso.
    /// <paramref name="contenuto"/> non porta il PDF: il test scrive lì la cartella del fascicolo
    /// (vedi <c>Lorchestratore_da_la_stessa_classe_dellesito_atteso</c>) — nessuno stato mutabile
    /// sull'istanza, sicuro con le estrazioni in parallelo dell'orchestratore.
    /// </summary>
    private sealed class GroundTruthDefinizioneDocumentExtractor(DefinizioneFascicolo definizione) : IDefinizioneDocumentExtractor
    {
        public async Task<IReadOnlyList<CampoEstrattoGenerico>> EstraiCampiAsync(Stream contenuto, string documentoId, string nomeFile, CancellationToken ct = default)
        {
            using var lettore = new StreamReader(contenuto, System.Text.Encoding.UTF8, leaveOpen: false);
            var cartella = await lettore.ReadToEndAsync(ct);

            var nomePascal = string.Concat(documentoId.Split('-').Select(p => char.ToUpperInvariant(p[0]) + p[1..]));
            var percorsoGt = Path.Combine(cartella, $"{nomePascal}.gt.json");
            var valoriGrezzi = LeggiGroundTruth(percorsoGt);
            return valoriGrezzi.Select(kv => MappaCampoDaGroundTruth(kv.Key, kv.Value, documentoId, definizione)).ToList();
        }
    }

    private static CampoEstrattoGenerico MappaCampoDaGroundTruth(string nome, string? valore, string documentoId, DefinizioneFascicolo definizione)
    {
        if (valore is null)
            return new CampoEstrattoGenerico(nome, null, 0, new Provenienza(documentoId, null, null), null, StatoCampo.Assente);

        var stato = StatoCampo.Presente;
        string? gravitaValidatore = null;
        string? nota = null;
        var validatore = definizione.Validatori.FirstOrDefault(v => v.Campo == nome);
        if (validatore is not null)
        {
            var esito = ValidatoriFormali.Valida(validatore.Tipo, valore);
            if (!esito.Valido)
            {
                gravitaValidatore = validatore.Gravita;
                nota = esito.Motivo;
                stato = InstradamentoEsito.Instrada(validatore.Gravita, statoForte: true) switch
                {
                    CanaleEsito.Blocca => StatoCampo.FormatoNonValido,
                    CanaleEsito.Segnala => StatoCampo.DaVerificare,
                    _ => StatoCampo.Presente,
                };
            }
        }

        return new CampoEstrattoGenerico(nome, valore, 1.0, new Provenienza(documentoId, null, valore), nota, stato, gravitaValidatore);
    }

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
                JsonValueKind.Number => proprieta.Value.GetDecimal().ToString(System.Globalization.CultureInfo.InvariantCulture),
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                JsonValueKind.Null => null,
                _ => proprieta.Value.GetRawText(),
            };
        }
        return risultato;
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "rubrics")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Impossibile trovare la radice del repo.");
    }
}
