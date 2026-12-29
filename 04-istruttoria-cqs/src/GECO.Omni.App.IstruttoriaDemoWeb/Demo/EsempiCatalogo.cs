using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using GECO.Omni.Istruttoria;

namespace GECO.Omni.App.IstruttoriaDemoWeb.Demo;

/// <summary>Un documento di un fascicolo d'esempio, con il file già selezionato per la resa da caricare.</summary>
internal sealed record EsempioDocumento(string DocumentoDefinitoId, string NomeFile, string FormatoSorgente, string PercorsoAssoluto);

/// <summary>
/// Un fascicolo reale del corpus, pronto per riempire una <see cref="UploadSession"/>.
/// </summary>
/// <param name="DataIstruttoria">
/// Punto 2: dichiarata nel manifest
/// (<c>fascicolo.json</c> → <c>data_istruttoria</c>), mai presa dall'orologio — un fascicolo del
/// corpus è statico (le finestre di validità dei suoi documenti sono fisse, generate una volta), la
/// galleria deve restare riproducibile negli anni a prescindere da quando gira davvero. Assente o non
/// interpretabile → <c>LeggiFascicolo</c> esclude il fascicolo dal catalogo (stesso trattamento di un
/// <c>fascicolo.json</c> malformato o con variante sconosciuta) — mai un ripiego silenzioso su "oggi".
/// </param>
internal sealed record EsempioFascicolo(string Id, string CasoId, string Titolare, string Variante, IReadOnlyList<EsempioDocumento> Documenti, DateOnly DataIstruttoria);

/// <summary>Un caso della galleria (una cartella del corpus) con i suoi fascicoli.</summary>
internal sealed record EsempioCaso(string Id, string Titolo, string Descrizione, IReadOnlyList<EsempioFascicolo> Fascicoli, EsitoAtteso? EsitoAtteso);

/// <summary>
/// Il segnale che un caso della galleria promette — dichiarato per ogni caso in
/// <c>data/demo_per_caso/esiti-attesi.json</c>,
/// non dedotto dal codice: così un nuovo caso è obbligato a dire cosa deve dimostrare, invece di
/// lasciare che descrizione (galleria) e comportamento reale (motore) crescano separati e si
/// disallineino in silenzio (esattamente il gap che ha permesso a P0/P1 di passare inosservati).
/// <see cref="Nodo"/> è l'id del nodo pipeline (<c>definizione.Pipeline</c>) che deve raggiungere lo
/// stato terminale implicato da <see cref="Tipo"/>; <see cref="Contiene"/> è una sottostringa
/// case-insensitive opzionale attesa nel <c>reason</c> dell'evento <c>outcome</c> finale. Verificato dal
/// vivo (2026-08-28): ogni tipo/nodo del file è stato osservato almeno una volta su un run reale,
/// tranne dove il nodo <c>coerenza</c> è coinvolto — bug noto (vedi <c>CLAUDE.md</c> di questo host,
/// sezione P1): quel nodo può non concludersi e produrre "Errore — controllo non concluso" al posto
/// del segnale promesso. Non è un difetto di questo manifest: è il sintomo reale reso visibile.
/// </summary>
internal sealed record EsitoAtteso(
    [property: JsonPropertyName("tipo")] string Tipo,
    [property: JsonPropertyName("nodo")] string? Nodo,
    [property: JsonPropertyName("contiene")] string? Contiene);

/// <summary>
/// Scansiona il corpus di esempi della definizione attiva (<see cref="DemoOptions.PercorsoEsempiPerDefinizione"/>)
/// e costruisce il catalogo della galleria guidata — equivalente generico di <c>EsempiCatalogo</c>
/// (App.CqsDemoWeb). Singleton dell'host, scansione pigra e cachata **per definizione**.
///
/// Supporta due schemi di <c>fascicolo.json</c>:
/// <list type="bullet">
/// <item><b>Nativo</b> (definizioni nuove, es. Fase 8): <c>{id, variante, titolare, documenti:[{documento_id, degrada_forte}]}</c>
/// — <c>documento_id</c> è già l'id in <c>documenti[]</c> della definizione, <c>variante</c> è già l'id in <c>varianti[]</c>.</item>
/// <item><b>Legacy</b> (corpus esistente <c>data/demo_per_caso</c>, riusato per <c>cqs</c> senza duplicare
/// 771 file): <c>{id, platea, variante, titolare, documenti:[{tipo, degrada_forte}]}</c> dove <c>platea</c>
/// è il nome breve cablato (<c>pensionato</c>/<c>statale</c>/<c>privato</c>) e <c>tipo</c> è il nome
/// PascalCase dell'enum <c>TipoDocumento</c> cablato — tradotti qui in kebab-case (id documento generico,
/// stessa convenzione con cui <c>data/definizioni/cqs.yaml</c> è stato tradotto: <c>ObisM</c> → <c>obis-m</c>)
/// e nella variante corrispondente via <paramref name="mappaVariantiLegacy"/>.</item>
/// </list>
/// </summary>
internal sealed partial class EsempiCatalogo(DefinizioneFascicolo definizione, string percorsoEsempi, string repoRoot, IReadOnlyDictionary<string, string> mappaVariantiLegacy)
{
    private const string VarianteBassaQualita = "bassa-qualita";

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private static readonly Regex RigaIndice = RigaIndiceRegex();
    [GeneratedRegex(@"^\|\s*\d+\s*\|\s*`([^`]+)`\s*\|\s*([^|]+?)\s*\|", RegexOptions.Multiline)]
    private static partial Regex RigaIndiceRegex();

    private static readonly Regex ConfineMaiuscola = ConfineMaiuscolaRegex();
    [GeneratedRegex("(?<!^)(?=[A-Z])")]
    private static partial Regex ConfineMaiuscolaRegex();

    private readonly Lock _lock = new();
    private IReadOnlyList<EsempioCaso>? _catalogo;

    private sealed record FascicoloJson(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("platea")] string? Platea,
        [property: JsonPropertyName("variante")] string? Variante,
        [property: JsonPropertyName("titolare")] string Titolare,
        [property: JsonPropertyName("documenti")] IReadOnlyList<FascicoloJsonDocumento> Documenti,
        [property: JsonPropertyName("data_istruttoria")] string? DataIstruttoria);

    private sealed record FascicoloJsonDocumento(
        [property: JsonPropertyName("tipo")] string? Tipo,
        [property: JsonPropertyName("documento_id")] string? DocumentoId,
        [property: JsonPropertyName("degrada_forte")] bool DegradaForte);

    public IReadOnlyList<EsempioCaso> Ottieni()
    {
        lock (_lock)
            return _catalogo ??= Scansiona();
    }

    public EsempioFascicolo? Trova(string casoId, string fascicoloId) =>
        Ottieni().FirstOrDefault(c => c.Id == casoId)?.Fascicoli.FirstOrDefault(f => f.Id == fascicoloId);

    private IReadOnlyList<EsempioCaso> Scansiona()
    {
        var radice = Path.Combine(repoRoot, percorsoEsempi);
        if (!Directory.Exists(radice))
            return [];

        var etichette = LeggiEtichetteIndice(Path.Combine(radice, "00-INDICE.md"));
        var esitiAttesi = LeggiEsitiAttesi(Path.Combine(radice, "esiti-attesi.json"));

        var casi = new List<EsempioCaso>();
        foreach (var cartellaCaso in Directory.GetDirectories(radice).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            var casoId = Path.GetFileName(cartellaCaso);
            var fascicoli = new List<EsempioFascicolo>();

            foreach (var cartellaFascicolo in Directory.GetDirectories(cartellaCaso).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
            {
                var fascicolo = LeggiFascicolo(casoId, cartellaFascicolo);
                if (fascicolo is not null)
                    fascicoli.Add(fascicolo);
            }

            if (fascicoli.Count == 0)
                continue;

            var (titolo, descrizione) = etichette.TryGetValue(casoId, out var etichetta)
                ? etichetta
                : (EtichettaDaCartella(casoId), "");
            esitiAttesi.TryGetValue(casoId, out var esitoAtteso);
            casi.Add(new EsempioCaso(casoId, titolo, descrizione, fascicoli, esitoAtteso));
        }

        return casi;
    }

    private EsempioFascicolo? LeggiFascicolo(string casoId, string cartellaFascicolo)
    {
        var percorsoJson = Path.Combine(cartellaFascicolo, "fascicolo.json");
        if (!File.Exists(percorsoJson))
            return null;

        FascicoloJson? fascicolo;
        try
        {
            fascicolo = JsonSerializer.Deserialize<FascicoloJson>(File.ReadAllText(percorsoJson), JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
        if (fascicolo is null)
            return null;

        var variante = RisolviVariante(fascicolo);
        if (variante is null || definizione.Varianti.All(v => v.Id != variante))
            return null;

        // Punto 2: assente o non in formato yyyy-MM-dd
        // esclude il fascicolo dal catalogo, mai un ripiego su DateTime.Now — vedi il commento su
        // EsempioFascicolo.DataIstruttoria per il perché.
        if (fascicolo.DataIstruttoria is not { Length: > 0 } dataTesto
            || !DateOnly.TryParseExact(dataTesto, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var dataIstruttoria))
            return null;

        var documenti = new List<EsempioDocumento>();
        foreach (var doc in fascicolo.Documenti)
        {
            var documentoId = RisolviDocumentoId(doc);
            if (documentoId is null || definizione.Documenti.All(d => d.Id != documentoId))
                continue;

            var nomeFile = SelezionaFile(fascicolo.Variante ?? "", documentoId, doc.DegradaForte);
            var percorso = Path.Combine(cartellaFascicolo, nomeFile);
            if (!File.Exists(percorso))
                continue;

            documenti.Add(new EsempioDocumento(documentoId, nomeFile, Path.GetExtension(nomeFile).TrimStart('.').ToLowerInvariant(), percorso));
        }

        return documenti.Count == 0
            ? null
            : new EsempioFascicolo(fascicolo.Id, casoId, fascicolo.Titolare, variante, documenti, dataIstruttoria);
    }

    private string? RisolviVariante(FascicoloJson fascicolo)
    {
        if (fascicolo.Platea is { Length: > 0 } platea)
            return mappaVariantiLegacy.GetValueOrDefault(platea, platea);
        return fascicolo.Variante;
    }

    private string? RisolviDocumentoId(FascicoloJsonDocumento doc)
    {
        if (doc.DocumentoId is { Length: > 0 } id)
            return id;
        return doc.Tipo is { Length: > 0 } tipo ? PascalAKebab(tipo) : null;
    }

    /// <summary>Traduce un nome PascalCase (es. <c>ObisM</c>, <c>AllegatoB1Noipa</c>) in kebab-case (<c>obis-m</c>, <c>allegato-b1-noipa</c>) — stessa convenzione usata per tradurre gli id documento di <c>data/definizioni/cqs.yaml</c>.</summary>
    private static string PascalAKebab(string pascal) => ConfineMaiuscola.Replace(pascal, "-").ToLowerInvariant();

    /// <summary>Stessa regola di <c>GalleriaCasiLoader.SelezionaFile</c> (Cqs.Core): <c>.pdf</c> di default, <c>.foto.jpg</c> per il documento <c>degrada_forte</c> della variante bassa-qualità. Il nome file su disco (schema legacy) usa ancora il nome PascalCase originale.</summary>
    private static string SelezionaFile(string variantePlateaGrezza, string documentoId, bool degradaForte)
    {
        var estensione = variantePlateaGrezza == VarianteBassaQualita && degradaForte ? ".foto.jpg" : ".pdf";
        var nomePascal = string.Concat(documentoId.Split('-').Select(p => char.ToUpperInvariant(p[0]) + p[1..]));
        return nomePascal + estensione;
    }

    private static Dictionary<string, (string Titolo, string Descrizione)> LeggiEtichetteIndice(string percorso)
    {
        var risultato = new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(percorso))
            return risultato;

        foreach (Match m in RigaIndice.Matches(File.ReadAllText(percorso)))
        {
            var cartella = m.Groups[1].Value.Trim();
            var testo = m.Groups[2].Value.Trim();
            var separatore = testo.IndexOf('—');
            var (titolo, descrizione) = separatore >= 0
                ? (testo[..separatore].Trim(), testo[(separatore + 1)..].Trim())
                : (testo, "");
            risultato[cartella] = (titolo, descrizione);
        }

        return risultato;
    }

    /// <summary>Legge <c>esiti-attesi.json</c> — assente o non parsabile non è un errore: i casi restano senza <see cref="EsitoAtteso"/>, non bloccano la galleria.</summary>
    private static Dictionary<string, EsitoAtteso> LeggiEsitiAttesi(string percorso)
    {
        if (!File.Exists(percorso))
            return [];
        try
        {
            var mappa = JsonSerializer.Deserialize<Dictionary<string, EsitoAtteso>>(File.ReadAllText(percorso), JsonOptions);
            return mappa is null
                ? []
                : mappa.Where(kv => !kv.Key.StartsWith('_')).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static string EtichettaDaCartella(string casoId)
    {
        var senzaPrefisso = Regex.Replace(casoId, @"^\d+-", "");
        return string.Join(' ', senzaPrefisso.Split('-')) is { Length: > 0 } s
            ? char.ToUpperInvariant(s[0]) + s[1..]
            : casoId;
    }
}
