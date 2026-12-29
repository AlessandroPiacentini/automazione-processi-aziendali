namespace GECO.Omni.Memory.Documents.Parsers;

/// <summary>
/// Delegates to the first registered <see cref="IDocumentParser"/> that reports
/// <see cref="IDocumentParser.CanParse"/> for the given MIME type.
///
/// <para>
/// <b>Non inventa mai un formato</b> (blocco "il pavimento", ordine di lavoro CQS, 1 settembre 2026):
/// prima di questa correzione, un'estensione non riconosciuta (compresa un'immagine — <c>.jpg</c>,
/// <c>.png</c>, ...) ricadeva su <c>text/plain</c> in <see cref="GuessFromUri"/>, e se nessun parser
/// dichiarava di gestire quel MIME <see cref="ParseAsync"/> usava comunque il primo parser registrato
/// (<c>?? _parsers.First()</c>) — i byte grezzi di un JPEG venivano letti come se fossero testo, e
/// l'LLM a valle inventava valori plausibili da rumore. Ora un'immagine è riconosciuta per quello che
/// è (MIME <c>image/*</c> reale, non <c>text/plain</c>) e, non avendo nessun parser testuale che la
/// gestisca, <see cref="ParseAsync"/> lancia <see cref="DocumentFormatNotSupportedException"/> —
/// esplicito, mai un ripiego silenzioso. Il percorso visivo (quando esiste) è un motore diverso,
/// mai questa classe.
/// </para>
/// </summary>
public sealed class CompositeDocumentParser : IDocumentParser
{
    private readonly IReadOnlyList<IDocumentParser> _parsers;

    /// <summary>Initialises with the ordered list of candidate parsers.</summary>
    public CompositeDocumentParser(IEnumerable<IDocumentParser> parsers)
        => _parsers = parsers.ToList();

    /// <inheritdoc/>
    public bool CanParse(string mimeType)
        => _parsers.Any(p => p.CanParse(mimeType));

    /// <inheritdoc/>
    public Task<ParsedDocument> ParseAsync(
        Stream content, string? sourceUri = null, CancellationToken ct = default)
    {
        var mimeType = sourceUri is not null ? GuessFromUri(sourceUri) : "application/octet-stream";
        var parser = _parsers.FirstOrDefault(p => p.CanParse(mimeType))
            ?? throw new DocumentFormatNotSupportedException(mimeType);

        return parser.ParseAsync(content, sourceUri, ct);
    }

    private static string GuessFromUri(string uri)
    {
        var ext = Path.GetExtension(uri).ToLowerInvariant();
        return ext switch
        {
            ".md"   => "text/markdown",
            ".html" => "text/html",
            ".htm"  => "text/html",
            ".pdf"  => "application/pdf",
            ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            ".txt"  => "text/plain",
            // Immagini: MIME reale, mai text/plain — nessun IDocumentParser oggi le gestisce
            // (il percorso visivo, quando esiste, non passa da qui), quindi ParseAsync lancia sempre
            // per queste estensioni. Deliberato: un JPEG deve fallire rumorosamente, non essere letto
            // come testo.
            ".jpg" or ".jpeg" => "image/jpeg",
            ".png"  => "image/png",
            ".webp" => "image/webp",
            ".tif" or ".tiff" => "image/tiff",
            ".bmp"  => "image/bmp",
            _       => "application/octet-stream",
        };
    }
}
