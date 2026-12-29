namespace GECO.Omni.Memory;

/// <summary>
/// Thrown by <see cref="IDocumentParser"/> implementations (and their composite) when no registered
/// parser can handle the document's MIME type — never silently falls back to a text parser that would
/// read binary content (an image, an unrecognized format) as if it were text.
/// </summary>
public sealed class DocumentFormatNotSupportedException : MemoryOperationException
{
    /// <summary>The MIME type that no parser could handle.</summary>
    public string MimeType { get; }

    /// <summary>Initialises a new instance for the given <paramref name="mimeType"/>.</summary>
    public DocumentFormatNotSupportedException(string mimeType)
        : base($"Nessun parser registrato per il tipo di contenuto '{mimeType}'.")
    {
        MimeType = mimeType;
    }
}
