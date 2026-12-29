using System.Collections.Concurrent;

namespace GECO.Omni.App.IstruttoriaDemoWeb.Demo;

/// <summary>
/// Un documento caricato dall'utente — equivalente generico di <c>UploadedDocument</c>
/// (App.CqsDemoWeb). <see cref="DocumentoDefinitoId"/> è l'id in <c>documenti[]</c> della definizione
/// attiva (non un enum C#), mutabile apposta: la conferma corregge le scelte dell'utente in-place.
/// </summary>
internal sealed class UploadedDocument
{
    public required string Id { get; init; }
    public required string NomeFile { get; init; }
    public required string FormatoSorgente { get; init; }
    public required byte[] Contenuto { get; init; }
    public string? DocumentoDefinitoId { get; set; }
    public double Confidence { get; set; }
    public string Metodo { get; set; } = "nessuno";
}

/// <summary>
/// Una sessione di caricamento libero — equivalente generico di <c>UploadSession</c>. <see cref="DefinizioneId"/>
/// fissa la definizione attiva per questa run (spec: la definizione arriva dal contesto, mai
/// dagli argomenti del tool — <c>IDefinizioneContextProvider</c> la legge da qui via
/// <see cref="UploadSessionStore"/>). <see cref="Variante"/> sostituisce <c>Platea</c>.
/// </summary>
internal sealed class UploadSession
{
    public required string Id { get; init; }
    public required string DefinizioneId { get; init; }
    public required DateTimeOffset CreatoIl { get; init; }
    public required List<UploadedDocument> Documenti { get; init; }
    public required string Variante { get; set; }

    /// <summary>
    /// Punto 2: la data di istruttoria dichiarata dal
    /// manifest del fascicolo (galleria, <c>fascicolo.json</c> → <c>data_istruttoria</c>) — <c>null</c>
    /// per il caricamento libero, dove <see cref="CalcolatoreDataIstruttoria.Adesso"/> resta l'unica
    /// fonte. Mai un ripiego silenzioso: la galleria pretende il campo (errore di caricamento se
    /// assente, <c>EsempiCatalogo</c>), non lo sostituisce con l'orologio.
    /// </summary>
    public DateOnly? DataIstruttoriaDichiarata { get; init; }
}

/// <summary>
/// Store in-memory delle sessioni di caricamento, singleton dell'host — stesso pattern di
/// <c>UploadSessionStore</c> (App.CqsDemoWeb): sopravvive tra <c>POST /api/upload</c> e il successivo
/// <c>GET /api/istruisci</c> (due richieste HTTP separate, SSE è GET-only). Nessuna persistenza,
/// pulizia best-effort delle sessioni più vecchie di 30 minuti (spec H6).
/// </summary>
internal sealed class UploadSessionStore
{
    private static readonly TimeSpan Scadenza = TimeSpan.FromMinutes(30);

    private readonly ConcurrentDictionary<string, UploadSession> _sessioni = new();

    public UploadSession Crea(string definizioneId, IReadOnlyList<UploadedDocument> documenti, string variante, DateOnly? dataIstruttoriaDichiarata = null)
    {
        PulisciScadute();
        var sessione = new UploadSession
        {
            Id = Guid.NewGuid().ToString("N"),
            DefinizioneId = definizioneId,
            CreatoIl = DateTimeOffset.UtcNow,
            Documenti = documenti.ToList(),
            Variante = variante,
            DataIstruttoriaDichiarata = dataIstruttoriaDichiarata,
        };
        _sessioni[sessione.Id] = sessione;
        return sessione;
    }

    public UploadSession? Trova(string id)
    {
        if (!_sessioni.TryGetValue(id, out var sessione))
            return null;
        if (DateTimeOffset.UtcNow - sessione.CreatoIl > Scadenza)
        {
            _sessioni.TryRemove(id, out _);
            return null;
        }
        return sessione;
    }

    public void Rimuovi(string id) => _sessioni.TryRemove(id, out _);

    private void PulisciScadute()
    {
        var soglia = DateTimeOffset.UtcNow - Scadenza;
        foreach (var (id, sessione) in _sessioni)
        {
            if (sessione.CreatoIl < soglia)
                _sessioni.TryRemove(id, out _);
        }
    }
}
