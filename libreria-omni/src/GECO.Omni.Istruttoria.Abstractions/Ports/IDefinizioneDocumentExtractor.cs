namespace GECO.Omni.Istruttoria;

/// <summary>Estrae i campi di un documento secondo lo schema della definizione attiva (equivalente generico di <c>IDocumentExtractor</c>, Cqs.Abstractions).</summary>
public interface IDefinizioneDocumentExtractor
{
    /// <summary>Estrae i campi dichiarati per <paramref name="documentoId"/>. Lancia <see cref="DocumentoIstruttoriaIlleggibileException"/> se il documento non produce testo/campi utilizzabili — mai un array vuoto silenzioso.</summary>
    Task<IReadOnlyList<CampoEstrattoGenerico>> EstraiCampiAsync(Stream contenuto, string documentoId, string nomeFile, CancellationToken ct = default);
}
