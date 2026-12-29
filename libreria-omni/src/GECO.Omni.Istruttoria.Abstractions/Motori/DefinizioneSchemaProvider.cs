namespace GECO.Omni.Istruttoria;

/// <summary>Accesso allo schema (documenti/campi) di una <see cref="DefinizioneFascicolo"/> — sostituisce lo <c>switch</c> di <c>DocumentExtractionSchemas</c> cablato.</summary>
public interface IDefinizioneSchemaProvider
{
    /// <summary>Il documento con l'id dato, o <c>null</c> se non definito.</summary>
    DocumentoDefinito? Documento(string documentoId);

    /// <summary>I campi del documento con l'id dato, vuoto se il documento non è definito.</summary>
    IReadOnlyList<CampoDefinito> CampiPer(string documentoId);

    /// <summary>Il primo campo con questo nome logico, cercato fra tutti i documenti (i nomi sono condivisi apposta fra schemi per abilitare il riscontro cross-documento).</summary>
    CampoDefinito? Campo(string nomeCampo);
}

/// <inheritdoc cref="IDefinizioneSchemaProvider"/>
public sealed class DefinizioneSchemaProvider : IDefinizioneSchemaProvider
{
    private readonly IReadOnlyDictionary<string, DocumentoDefinito> _perDocumento;
    private readonly IReadOnlyDictionary<string, CampoDefinito> _perCampo;

    /// <summary>Indicizza documenti e campi della definizione data.</summary>
    public DefinizioneSchemaProvider(DefinizioneFascicolo definizione)
    {
        _perDocumento = definizione.Documenti.ToDictionary(d => d.Id);
        _perCampo = definizione.Documenti
            .SelectMany(d => d.Campi)
            .GroupBy(c => c.Nome)
            .ToDictionary(g => g.Key, g => g.First());
    }

    /// <inheritdoc />
    public DocumentoDefinito? Documento(string documentoId) => _perDocumento.GetValueOrDefault(documentoId);

    /// <inheritdoc />
    public IReadOnlyList<CampoDefinito> CampiPer(string documentoId) => Documento(documentoId)?.Campi ?? [];

    /// <inheritdoc />
    public CampoDefinito? Campo(string nomeCampo) => _perCampo.GetValueOrDefault(nomeCampo);
}
