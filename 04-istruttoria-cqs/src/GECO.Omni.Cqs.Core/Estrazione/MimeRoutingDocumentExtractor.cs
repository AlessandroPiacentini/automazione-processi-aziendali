using GECO.Omni.Memory;

namespace GECO.Omni.Cqs.Core;

/// <summary>
/// Router testo-vs-immagine davanti a due <see cref="IDocumentExtractor"/> (R4, §4.2 del piano di
/// readiness: «un router davanti decide testo-vs-immagine dal MIME. Un solo contratto a valle»).
/// Decide dall'estensione di <c>nomeFile</c> — stessa idea di
/// <c>Memory.Documents.Parsers.CompositeDocumentParser.GuessFromUri</c>, ma qui la scelta è binaria
/// (immagine → <see cref="VisionDocumentExtractor"/>, tutto il resto → il percorso testo, che a sua
/// volta instrada PDF/DOCX/testo tramite <see cref="IDocumentParser"/>). Nessun <c>nomeFile</c> →
/// percorso testo per default (comportamento preesistente, invariato).
/// </summary>
public sealed class MimeRoutingDocumentExtractor(
    IDocumentExtractor estrattoreTesto,
    IDocumentExtractor estrattoreVisione) : IDocumentExtractor
{
    private static readonly HashSet<string> EstensioniImmagine =
        new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".webp" };

    /// <inheritdoc/>
    public Task<IReadOnlyList<CampoEstratto>> EstraiCampiAsync(
        Stream contenuto, TipoDocumento tipo, string documentoFonteId, string? nomeFile = null, CancellationToken ct = default)
    {
        var estensione = nomeFile is null ? null : Path.GetExtension(nomeFile);
        var estrattore = estensione is not null && EstensioniImmagine.Contains(estensione)
            ? estrattoreVisione
            : estrattoreTesto;

        return estrattore.EstraiCampiAsync(contenuto, tipo, documentoFonteId, nomeFile, ct);
    }
}
