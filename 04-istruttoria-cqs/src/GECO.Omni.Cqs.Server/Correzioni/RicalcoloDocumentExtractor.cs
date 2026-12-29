using GECO.Omni.Istruttoria;

namespace GECO.Omni.Cqs.Server.Correzioni;

/// <summary>
/// L'"estrattore" di un ricalcolo (ADR-05): non legge mai il documento, non chiama mai il modello —
/// restituisce i campi dell'ultima estrazione reale della pratica, con le correzioni applicate sopra.
/// Passato a <c>OrchestratoreIstruttoria</c> al posto dell'estrattore vero: i passi a valle (validatori,
/// confronti, completezza, calcoli, derivazione esito) girano esattamente come su un'esecuzione
/// normale — è il modo in cui "ripete solo i passi deterministici" resta un fatto strutturale (questa
/// classe non ha nessun canale verso <c>IEstrattoreFactory</c>/un client LLM), non una promessa.
/// </summary>
public sealed class RicalcoloDocumentExtractor(
    IReadOnlyDictionary<string, IReadOnlyList<CampoEstrattoGenerico>> campiBase,
    IReadOnlyDictionary<(string DocumentoId, string Campo), string> valoriCorretti) : IDefinizioneDocumentExtractor
{
    public Task<IReadOnlyList<CampoEstrattoGenerico>> EstraiCampiAsync(Stream contenuto, string documentoId, string nomeFile, CancellationToken ct = default)
    {
        if (!campiBase.TryGetValue(documentoId, out var campiOriginali))
            return Task.FromResult<IReadOnlyList<CampoEstrattoGenerico>>([]);

        var risultato = campiOriginali.Select(campo =>
        {
            if (!valoriCorretti.TryGetValue((documentoId, campo.Nome), out var valoreCorretto))
                return campo;

            // Un campo corretto torna sempre "Presente" con confidenza 1.0 — è un fatto dichiarato da
            // un operatore autenticato, non più un'estrazione da verificare (stessa logica di
            // TrattamentoValidatoreFormale per un valore riparato con successo, Istruttoria.Core).
            return campo with { Valore = valoreCorretto, Stato = StatoCampo.Presente, GravitaValidatore = null, Nota = "Corretto dall'operatore." };
        }).ToList();

        return Task.FromResult<IReadOnlyList<CampoEstrattoGenerico>>(risultato);
    }
}
