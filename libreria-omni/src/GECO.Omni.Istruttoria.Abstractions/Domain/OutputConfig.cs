namespace GECO.Omni.Istruttoria;

/// <summary>
/// Un output/documento dichiarato nella definizione (D4, `ORDINE-LAVORO-demo-rapportino-fattura.md`
/// §4.3/§5.4) — simmetrico a <see cref="CalcoloConfig"/>: quando <see cref="Motore"/> è
/// <see cref="MotoreCalcoloValori.CSharp"/>, <see cref="Riferimento"/> risolve a un
/// <see cref="IGeneratoreDocumento"/> registrato nella composition root (indicizzato per la stessa
/// stringa, mai per riflessione a runtime — la risoluzione per riflessione di V37 è solo una
/// sanity-check una tantum a validazione, stesso principio di V11 per <see cref="ICalcoloDominio"/>).
/// <see cref="Campi"/> mappa un nome logico (quello che <see cref="IGeneratoreDocumento"/> si aspetta,
/// es. <c>"Cliente"</c>) a un identificatore risolvibile nel contesto della pratica (campo, variabile
/// di contesto o uscita di un <c>calcoli[]</c> — regola V38).
/// </summary>
public sealed record OutputConfig(
    string Id,
    string Nome,
    string Motore,
    string? Riferimento,
    IReadOnlyDictionary<string, string> Campi,
    IReadOnlyDictionary<string, object?> Parametri);
