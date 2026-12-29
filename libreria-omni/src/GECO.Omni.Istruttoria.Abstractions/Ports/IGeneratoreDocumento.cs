namespace GECO.Omni.Istruttoria;

/// <summary>
/// Produce un documento di uscita dai valori consolidati della pratica (D4, `ORDINE-LAVORO-demo-rapportino-fattura.md`
/// §4.3) — simmetrico a <see cref="ICalcoloDominio"/>, stesso principio: registrato per stringa nella
/// composition root (mai risolto per riflessione), <see cref="Id"/> deve combaciare con <c>output[].riferimento</c>
/// nella definizione che lo referenzia.
/// </summary>
public interface IGeneratoreDocumento
{
    /// <summary>Id dichiarato in <c>output[].riferimento</c> della definizione. Mai un percorso o un tipo.</summary>
    string Id { get; }

    /// <summary>Genera il documento dai valori consolidati della pratica (<paramref name="contesto"/>, mappati da <c>output[].campi</c>) e dai parametri statici dichiarati in <c>output[].parametri</c>.</summary>
    Task<RisultatoDocumento> GeneraAsync(
        IReadOnlyDictionary<string, Valore> contesto,
        IReadOnlyDictionary<string, object?> parametri,
        CancellationToken ct);
}

/// <summary>Il documento generato: byte grezzi + avvisi da mostrare (es. esiti di <c>QRBill.Validate</c>) + metadati (es. riferimento QRR, numero fattura).</summary>
public sealed record RisultatoDocumento(
    string NomeFile,
    string MimeType,
    byte[] Contenuto,
    IReadOnlyList<AvvisoDocumento> Avvisi,
    IReadOnlyDictionary<string, string> Metadati);

/// <summary>Un avviso prodotto durante la generazione di un documento (es. un messaggio di validazione QR-fattura).</summary>
public sealed record AvvisoDocumento(string Codice, string Messaggio, string Gravita);
