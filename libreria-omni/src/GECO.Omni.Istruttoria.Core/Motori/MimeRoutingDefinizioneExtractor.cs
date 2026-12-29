namespace GECO.Omni.Istruttoria.Core.Motori;

/// <summary>
/// Router testo-vs-immagine davanti a due <see cref="IDefinizioneDocumentExtractor"/> — equivalente
/// generico di <c>MimeRoutingDocumentExtractor</c> (Cqs.Core), D3 dell'ordine di lavoro Demo 1.
/// Decide dall'estensione del nome file, stesso principio di
/// <c>Memory.Documents.Parsers.CompositeDocumentParser.GuessFromUri</c>: immagine
/// (<c>.jpg</c>/<c>.jpeg</c>/<c>.png</c>/<c>.webp</c>) → <see cref="VisionDefinizioneExtractor"/>,
/// tutto il resto (inclusa un'estensione non riconosciuta) → il percorso testo
/// (<see cref="SchemaGuidedDefinizioneExtractor"/>).
/// </summary>
public sealed class MimeRoutingDefinizioneExtractor(
    IDefinizioneDocumentExtractor estrattoreTesto,
    IDefinizioneDocumentExtractor estrattoreVisione) : IDefinizioneDocumentExtractor
{
    private static readonly HashSet<string> EstensioniImmagine =
        new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".webp" };

    /// <inheritdoc />
    public Task<IReadOnlyList<CampoEstrattoGenerico>> EstraiCampiAsync(
        Stream contenuto, string documentoId, string nomeFile, CancellationToken ct = default)
    {
        var estensione = Path.GetExtension(nomeFile);
        var estrattore = estensione.Length > 0 && EstensioniImmagine.Contains(estensione)
            ? estrattoreVisione
            : estrattoreTesto;

        return estrattore.EstraiCampiAsync(contenuto, documentoId, nomeFile, ct);
    }
}
