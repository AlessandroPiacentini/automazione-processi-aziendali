namespace GECO.Omni.Istruttoria;

/// <summary>
/// F2.3 (22/09): servizio di passo tipizzato — esegue lo screening AML/PEP del soggetto della pratica
/// corrente. Adattatore sottile su <see cref="IAmlScreeningGenerico"/> (Istruttoria.Abstractions):
/// estratto da <c>ScreeningAmlTool</c> (Istruttoria.Tools, ora un guscio che chiama qui) — stessa logica
/// (nominativo composto server-side dai campi dichiarati in <c>aml.campo_soggetto</c>, mai da un
/// argomento), nessun comportamento cambiato. Le due validazioni che il tool restituiva come
/// <c>ErrorResult</c> (aml non attivo, nominativo non componibile) sono ora eccezioni
/// <see cref="InvalidOperationException"/> con lo stesso testo — il tool le intercetta già nel proprio
/// catch generico e produce lo stesso JSON `{error: message}` di prima.
/// </summary>
public sealed class PassoAml(IAmlScreeningGenerico amlScreeningService)
{
    /// <summary>Ingresso: l'id cliente (per tracciare lo screening), la pratica e la definizione attiva. Risultato: <see cref="EsitoScreeningAmlGenerico"/> (esistente, invariato).</summary>
    /// <exception cref="InvalidOperationException">L'AML non è attivo per la definizione, o nessun valore è stato estratto per i campi dichiarati in <c>aml.campo_soggetto</c>.</exception>
    public Task<EsitoScreeningAmlGenerico> EseguiAsync(string clienteId, PraticaGenerica pratica, DefinizioneFascicolo definizione, CancellationToken ct = default)
    {
        if (!definizione.Aml.Attivo)
            throw new InvalidOperationException($"Lo screening AML non è attivo per la definizione '{definizione.Id}'.");

        var nominativo = ComponiNominativo(pratica, definizione);
        if (string.IsNullOrWhiteSpace(nominativo))
            throw new InvalidOperationException(
                $"Impossibile comporre il nominativo dai campi dichiarati in 'aml.campo_soggetto' ('{definizione.Aml.CampoSoggetto}'): nessun valore estratto.");

        return amlScreeningService.VerificaAsync(clienteId, nominativo, ct);
    }

    /// <summary>Concatena con uno spazio i valori consolidati dei campi dichiarati in <c>aml.campo_soggetto</c> (separati da virgola), nell'ordine dichiarato — es. <c>"Nome, Cognome"</c> → <c>"Danilo Mezzetta"</c>.</summary>
    private static string ComponiNominativo(PraticaGenerica pratica, DefinizioneFascicolo definizione)
    {
        if (definizione.Aml.CampoSoggetto is not { Length: > 0 } dichiarazione)
            return "";

        var contesto = ConsolidamentoPratica.ContestoEspressioni(pratica, definizione);
        var parti = dichiarazione.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(nome => contesto.TryGetValue(nome, out var valore) && valore.Tipo == TipoValore.Stringa ? valore.Stringa : null)
            .Where(v => !string.IsNullOrWhiteSpace(v));

        return string.Join(' ', parti);
    }
}
