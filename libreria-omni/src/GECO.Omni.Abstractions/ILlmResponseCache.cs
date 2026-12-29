namespace GECO.Omni.Abstractions;

/// <summary>
/// Una risposta del modello conservata per una richiesta identica: quello che serve a restituire la stessa <see cref="AiResponse"/> senza chiamare il provider.
/// </summary>
/// <param name="Text">Il testo della risposta (il JSON dell'estrazione).</param>
/// <param name="Status">Lo stato riportato dal provider (<c>completed</c>…).</param>
/// <param name="Usage">L'uso della chiamata che l'ha prodotta (informativo: un riuso costa 0).</param>
/// <param name="CreatedAt">Quando è stata prodotta.</param>
public sealed record CachedLlmResponse(string Text, string? Status, AiUsage? Usage, DateTimeOffset CreatedAt);

/// <summary>
/// La cache delle risposte del modello, per chiave (l'impronta di tutto ciò che determina la risposta: vedi <c>Estrazione.ClientConCacheLlm</c>). L'archivio decide dove vive e per quanto (nel servizio: nello SQLite del tenant,
/// con una scadenza). Il tenant è del contesto dell'host, mai della chiave. Le implementazioni non lanciano per un archivio indisponibile: un errore è un mancato riuso (<c>null</c>), mai un'estrazione persa.
/// </summary>
public interface ILlmResponseCache
{
    /// <summary>La risposta conservata per la chiave, se c'è e non è scaduta; un riuso aggiorna l'ultimo uso.</summary>
    Task<CachedLlmResponse?> GetAsync(string key, CancellationToken ct = default);

    /// <summary>Conserva (o sostituisce) la risposta per la chiave.</summary>
    Task PutAsync(string key, CachedLlmResponse response, CancellationToken ct = default);
}
