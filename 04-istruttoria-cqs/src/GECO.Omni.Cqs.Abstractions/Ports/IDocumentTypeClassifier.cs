namespace GECO.Omni.Cqs;

/// <summary>
/// Riconosce autonomamente il <see cref="TipoDocumento"/> di un documento non ancora classificato —
/// serve al percorso di caricamento libero del portale demo (<c>GECO.Omni.App.CqsDemoWeb</c>), dove
/// l'utente trascina una cartella qualunque e il sistema deve capire da solo cosa contiene ogni file,
/// invece di leggere il tipo da un manifest precompilato (come fa <c>GalleriaCasiLoader</c> per il
/// corpus curato). Specchia <see cref="IDocumentExtractor"/> nella forma, ma risponde alla domanda
/// "che documento è questo" invece di "quali campi contiene".
/// </summary>
public interface IDocumentTypeClassifier
{
    /// <summary>
    /// Determina il <see cref="TipoDocumento"/> più probabile per il contenuto dato, tipicamente
    /// combinando un'euristica sul nome file (gratuita) con un fallback sul contenuto (una chiamata
    /// AI) quando il nome non basta.
    /// </summary>
    /// <param name="contenuto">Contenuto grezzo del documento (byte stream, non ancora parsato).</param>
    /// <param name="nomeFile">Nome del file originale, usato sia come indizio sia per instradare testo/immagine.</param>
    /// <param name="ct">Token di cancellazione.</param>
    Task<ClassificazioneDocumento> ClassificaAsync(Stream contenuto, string nomeFile, CancellationToken ct = default);
}

/// <summary>
/// Esito del riconoscimento automatico di un documento. <paramref name="Tipo"/> è <c>null</c>
/// quando il classificatore non riesce a decidere con sufficiente sicurezza — non un errore: il
/// chiamante (l'anteprima di caricamento) mostra il file come "non riconosciuto" e lascia
/// all'utente la scelta manuale, invece di far fallire l'intero caricamento per un file ambiguo.
/// </summary>
/// <param name="Tipo">Il tipo riconosciuto, o <c>null</c> se non determinabile con sufficiente sicurezza.</param>
/// <param name="Confidence">Confidenza del riconoscimento, in [0,1]. 0 quando <paramref name="Tipo"/> è <c>null</c>.</param>
/// <param name="Metodo">
/// Come è stato (tentato di) riconoscere il documento — <c>"nome file"</c> (euristica gratuita, il
/// nome coincide con un valore dell'enum), <c>"contenuto"</c> (fallback AI su testo/immagine del
/// documento) o <c>"nessuno"</c> (nessun metodo ha prodotto un esito). Mostrato in anteprima
/// all'utente, così capisce quando il sistema ha dovuto "guardare dentro" il file.
/// </param>
public sealed record ClassificazioneDocumento(TipoDocumento? Tipo, double Confidence, string Metodo);
