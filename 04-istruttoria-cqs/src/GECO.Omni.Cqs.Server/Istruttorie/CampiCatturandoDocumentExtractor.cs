using System.Collections.Concurrent;
using GECO.Omni.Istruttoria;

namespace GECO.Omni.Cqs.Server.Istruttorie;

/// <summary>
/// Decoratore attorno all'estrattore reale — cattura i campi restituiti per ogni documento, senza
/// cambiarne il comportamento. Serve perché <c>OrchestratoreIstruttoria</c> (Istruttoria.Core) non
/// espone i campi estratti nei suoi eventi (<c>EventoIstruttoria</c> porta solo lo stato aggregato,
/// <c>StatoIstruttoria</c>/<c>EsitoIstruttoria</c>) — questo è l'unico punto in cui il prodotto può
/// osservarli, per popolare la tabella storica <c>campi_estratti</c> (§6) e per F3.3 (valore effettivo,
/// correzioni). Thread-safe: l'orchestratore estrae i documenti in parallelo.
/// </summary>
public sealed class CampiCatturandoDocumentExtractor(IDefinizioneDocumentExtractor interno) : IDefinizioneDocumentExtractor
{
    private readonly ConcurrentDictionary<string, IReadOnlyList<CampoEstrattoGenerico>> _catturati = new();

    public IReadOnlyDictionary<string, IReadOnlyList<CampoEstrattoGenerico>> CampiPerDocumento => _catturati;

    public async Task<IReadOnlyList<CampoEstrattoGenerico>> EstraiCampiAsync(Stream contenuto, string documentoId, string nomeFile, CancellationToken ct = default)
    {
        var campi = await interno.EstraiCampiAsync(contenuto, documentoId, nomeFile, ct);
        _catturati[documentoId] = campi;
        return campi;
    }
}
