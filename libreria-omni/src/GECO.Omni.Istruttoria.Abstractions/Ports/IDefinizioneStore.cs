namespace GECO.Omni.Istruttoria;

/// <summary>
/// Accesso alle definizioni di fascicolo disponibili (spec §2.1, <c>data/definizioni/</c>).
/// Implementazione su filesystem in <c>Istruttoria.Core</c> (<c>FileSystemDefinizioneStore</c>),
/// pigra e cachata — stesso pattern di <c>EsempiCatalogo</c> (App.CqsDemoWeb).
/// </summary>
public interface IDefinizioneStore
{
    /// <summary>Gli id delle definizioni caricabili (nome file senza estensione), ordinati.</summary>
    Task<IReadOnlyList<string>> ElencaIdAsync(CancellationToken ct = default);

    /// <summary>La definizione con l'id dato, o <c>null</c> se non esiste. Non lancia su definizione non valida — vedi <see cref="ValidaAsync"/>.</summary>
    Task<DefinizioneFascicolo?> OttieniAsync(string id, CancellationToken ct = default);

    /// <summary>Il risultato di validazione (spec §3.4) per la definizione con l'id dato.</summary>
    Task<RisultatoValidazione?> ValidaAsync(string id, CancellationToken ct = default);
}
