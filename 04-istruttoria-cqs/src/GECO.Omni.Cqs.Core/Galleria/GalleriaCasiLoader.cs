using System.Text.Json;
using System.Text.Json.Serialization;

namespace GECO.Omni.Cqs.Core;

/// <summary>
/// Legge il manifest del corpus realistico (<c>data/cqs-demo/corpus/realistico/cqs-corpus/manifest.json</c>,
/// 25 fascicoli — dataset canonico unico, task <c>cqs-task-consolidamento-dataset.md</c>) e carica i
/// fascicoli come <see cref="Pratica"/> + contenuto grezzo binario di ogni documento (PDF o JPEG, mai
/// testo semplice: i documenti del corpus sono in forma reale). Nessuna dipendenza da un LLM: i
/// documenti vengono caricati così come sono su disco, non ancora estratti
/// (<see cref="DocumentoPratica.Campi"/> vuoto) — l'estrazione è compito di
/// <see cref="IDocumentExtractor"/> (via <c>MimeRoutingDocumentExtractor</c>), a valle.
/// <para>
/// Sostituisce il vecchio loader della galleria testuale a 8 casi (<c>data/cqs-demo/casi/</c>,
/// FASE 9, ritirata): stesso nome di classe (adattata, non riscritta da zero come nuovo tipo) per
/// minimizzare l'impatto su chi la consuma già (<c>AddCqsCore()</c>), ma schema del manifest e
/// formato dei documenti completamente diversi — vedi <see cref="CasoGalleria"/>/<see cref="DocumentoGalleria"/>.
/// </para>
/// <para>
/// <b>Selezione della resa per documento</b> (scelta esplicita del task, non lasciata al loader):
/// <c>.pdf</c> (rendition pulita) di default per ogni documento; per i fascicoli di variante
/// <c>bassa-qualita</c>, il documento marcato <c>degrada_forte</c> nel manifest usa invece la foto
/// smartphone degradata (<c>.foto.jpg</c>) — è l'unico punto del corpus pensato apposta per esercitare
/// (ed essere rifiutato da) il gate di qualità immagine di <c>VisionDocumentExtractor</c>. Tutti gli
/// altri documenti, in tutti gli altri fascicoli, restano sulla resa pulita.
/// </para>
/// </summary>
public sealed class GalleriaCasiLoader(GalleriaCasiOptions? options = null)
{
    private readonly GalleriaCasiOptions _options = options ?? new GalleriaCasiOptions();

    private const string VarianteBassaQualita = "bassa-qualita";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private sealed record ManifestDocumentoVoce(
        [property: JsonPropertyName("tipo")] string Tipo,
        [property: JsonPropertyName("html")] string? Html,
        [property: JsonPropertyName("ground_truth")] string? GroundTruth,
        [property: JsonPropertyName("degrada_forte")] bool DegradaForte);

    private sealed record ManifestFascicolo(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("platea")] string Platea,
        [property: JsonPropertyName("variante")] string Variante,
        [property: JsonPropertyName("titolare")] string Titolare,
        [property: JsonPropertyName("codice_fiscale")] string? CodiceFiscale,
        [property: JsonPropertyName("idoneo_atteso")] bool IdoneoAtteso,
        [property: JsonPropertyName("note")] string? Note,
        [property: JsonPropertyName("documenti")] IReadOnlyList<ManifestDocumentoVoce> Documenti);

    private sealed record ManifestFile(
        [property: JsonPropertyName("generato")] string? Generato,
        [property: JsonPropertyName("seed")] int Seed,
        [property: JsonPropertyName("fascicoli")] List<ManifestFascicolo>? Fascicoli);

    private static Platea PlateaDa(string valore) => valore switch
    {
        "pensionato" => Platea.PensionatoInps,
        "statale" => Platea.DipendentePubblicoNoiPA,
        "privato" => Platea.DipendentePrivato,
        _ => throw new CqsDomainException($"Platea '{valore}' sconosciuta nel manifest del corpus realistico."),
    };

    /// <summary>
    /// Nome del file da usare come input per questo documento — <c>.pdf</c> di default, o
    /// <c>.foto.jpg</c> per il documento <c>degrada_forte</c> del fascicolo <c>bassa-qualita</c>
    /// (vedi il commento XML della classe).
    /// </summary>
    private static string SelezionaFile(ManifestFascicolo fascicolo, ManifestDocumentoVoce documento)
    {
        var estensione = fascicolo.Variante == VarianteBassaQualita && documento.DegradaForte
            ? ".foto.jpg"
            : ".pdf";
        return documento.Tipo + estensione;
    }

    private static CasoGalleria MappaFascicolo(ManifestFascicolo f) => new(
        Id: f.Id,
        Platea: PlateaDa(f.Platea),
        Variante: f.Variante,
        Titolare: f.Titolare,
        CodiceFiscale: f.CodiceFiscale,
        IdoneoAtteso: f.IdoneoAtteso,
        Note: f.Note,
        PraticaIdSuggerito: f.Id,
        Documenti: f.Documenti.Select(d =>
        {
            var file = SelezionaFile(f, d);
            return new DocumentoGalleria(
                Id: d.Tipo,
                Tipo: Enum.Parse<TipoDocumento>(d.Tipo),
                File: file,
                FormatoSorgente: Path.GetExtension(file).TrimStart('.'));
        }).ToList());

    /// <summary>Legge il manifest e restituisce i descrittori dei 25 fascicoli, senza caricarne i documenti.</summary>
    public async Task<IReadOnlyList<CasoGalleria>> CaricaManifestAsync(CancellationToken ct = default)
    {
        if (!File.Exists(_options.PercorsoManifest))
            throw new CqsDomainException($"Manifest del corpus non trovato in '{_options.PercorsoManifest}'.");

        await using var stream = File.OpenRead(_options.PercorsoManifest);
        var file = await JsonSerializer.DeserializeAsync<ManifestFile>(stream, JsonOptions, ct);
        return file?.Fascicoli?.Select(MappaFascicolo).ToList()
            ?? throw new CqsDomainException("Manifest del corpus vuoto o non deserializzabile.");
    }

    /// <summary>
    /// Carica il fascicolo di un caso: la <see cref="Pratica"/> (documenti non ancora estratti) e il
    /// contenuto grezzo binario di ciascun documento, indicizzato per <see cref="DocumentoGalleria.Id"/>.
    /// </summary>
    public async Task<FascicoloGalleria> CaricaFascicoloAsync(string casoId, string tenantId, CancellationToken ct = default)
    {
        var casi = await CaricaManifestAsync(ct);
        var caso = casi.FirstOrDefault(c => c.Id == casoId)
            ?? throw new CqsDomainException($"Fascicolo '{casoId}' non presente nel manifest del corpus.");

        // La cartella dei documenti si risolve rispetto alla posizione del manifest stesso + l'Id del
        // fascicolo (stessa convenzione già in uso per AmlScreeningOptions.PercorsoLista) — per restare
        // corretto indipendentemente dalla working directory del processo, es. nei test dove la
        // working directory è la cartella di output del progetto, non la radice del repo.
        var manifestDir = Path.GetDirectoryName(Path.GetFullPath(_options.PercorsoManifest)) ?? ".";
        var cartellaCaso = Path.Combine(manifestDir, caso.Id);

        var documenti = new List<DocumentoPratica>();
        var contenuti = new Dictionary<string, byte[]>();

        foreach (var doc in caso.Documenti)
        {
            var percorso = Path.Combine(cartellaCaso, doc.File);
            if (!File.Exists(percorso))
                throw new CqsDomainException($"Documento '{percorso}' del fascicolo '{casoId}' non trovato.");

            contenuti[doc.Id] = await File.ReadAllBytesAsync(percorso, ct);
            documenti.Add(new DocumentoPratica(doc.Id, doc.Tipo, doc.File, doc.FormatoSorgente, []));
        }

        var pratica = new Pratica(caso.PraticaIdSuggerito, tenantId, caso.Platea, documenti);
        return new FascicoloGalleria(pratica, contenuti);
    }

    /// <summary>Carica il fascicolo di un caso e lo salva in <paramref name="store"/> (pratica + contenuto binario di ogni documento).</summary>
    public async Task<Pratica> CaricaESalvaFascicoloAsync(
        string casoId, string tenantId, IPraticaStore store, CancellationToken ct = default)
    {
        var fascicolo = await CaricaFascicoloAsync(casoId, tenantId, ct);
        await store.SaveAsync(fascicolo.Pratica, ct);

        foreach (var (documentoId, bytes) in fascicolo.ContenutiDocumenti)
        {
            await using var contenuto = new MemoryStream(bytes);
            await store.SaveDocumentContentAsync(tenantId, documentoId, contenuto, ct);
        }

        return fascicolo.Pratica;
    }
}
