using GECO.Omni.Istruttoria;
using GECO.Omni.Istruttoria.Core.Motori;

namespace GECO.Omni.App.IstruttoriaDemoWeb.Demo;

/// <summary>
/// Logica condivisa tra <c>POST /api/upload</c> e <c>POST /api/esempi/{casoId}/{fascicoloId}</c> —
/// equivalente generico di <c>AnteprimaCaricamento</c> (App.CqsDemoWeb). Usa
/// <see cref="IDefinizioneDocumentTypeClassifier"/> (Istruttoria.Core) al posto del classificatore
/// cablato: il catalogo di tipi possibili viene dalla definizione attiva, non da un enum.
/// </summary>
internal static class AnteprimaCaricamento
{
    public static async Task<UploadSession> CreaSessioneAsync(
        string definizioneId,
        IReadOnlyList<(string NomeFile, string Formato, byte[] Bytes)> letti,
        IDefinizioneDocumentTypeClassifier classifier,
        IDefinizioneVarianteInferenza varianteInferenza,
        UploadSessionStore store,
        string? varianteNota,
        CancellationToken ct,
        DateOnly? dataIstruttoriaDichiarata = null)
    {
        var classificazioni = new ClassificazioneDocumentoGenerica?[letti.Count];
        await Task.WhenAll(letti.Select(async (voce, i) =>
        {
            using var contenuto = new MemoryStream(voce.Bytes);
            classificazioni[i] = await classifier.ClassificaAsync(contenuto, voce.NomeFile, ct);
        }));

        var idUsati = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var documenti = new List<UploadedDocument>();
        for (var i = 0; i < letti.Count; i++)
        {
            var (nomeFile, formato, bytes) = letti[i];
            var classificazione = classificazioni[i];
            documenti.Add(new UploadedDocument
            {
                Id = UploadFiltro.GeneraIdUnivoco(idUsati),
                NomeFile = nomeFile,
                FormatoSorgente = formato,
                Contenuto = bytes,
                DocumentoDefinitoId = classificazione?.TipoDocumentoId,
                Confidence = classificazione?.Confidence ?? 0,
                Metodo = classificazione?.Metodo ?? "nessuno",
            });
        }

        var variante = varianteNota
            ?? varianteInferenza.Deduci(documenti.Where(d => d.DocumentoDefinitoId is not null).Select(d => d.DocumentoDefinitoId!));
        return store.Crea(definizioneId, documenti, variante, dataIstruttoriaDichiarata);
    }

    /// <summary>Forma della risposta di anteprima — identica per i due percorsi, unico punto di verità per il front-end.</summary>
    public static object AnteprimaDa(DefinizioneFascicolo definizione, UploadSession sessione, IReadOnlyList<string> avvisi) => new
    {
        uploadId = sessione.Id,
        variante = sessione.Variante,
        documenti = sessione.Documenti.Select(d =>
        {
            var documentoDefinito = d.DocumentoDefinitoId is not null
                ? definizione.Documenti.FirstOrDefault(doc => doc.Id == d.DocumentoDefinitoId)
                : null;
            var comeFoto = d.FormatoSorgente is "jpg" or "jpeg";
            return new
            {
                id = d.Id,
                nome = d.NomeFile,
                formato = d.FormatoSorgente,
                tipo = d.DocumentoDefinitoId,
                tipoLabel = documentoDefinito?.Nome ?? "Non riconosciuto",
                icona = documentoDefinito?.IconaValida(comeFoto) ?? "help",
                metodo = d.Metodo,
                confidence = d.Confidence,
                url = $"/api/upload/{sessione.Id}/file/{Uri.EscapeDataString(d.Id)}",
            };
        }),
        avvisi,
    };
}
