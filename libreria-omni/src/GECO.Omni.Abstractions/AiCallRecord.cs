namespace GECO.Omni.Abstractions;

/// <summary>
/// Una chiamata a un modello, riuscita o no, come la vede il provider: è ciò che <see cref="IAiUsageSink.RecordAsync(AiCallRecord)"/> riceve.
/// Il provider lo emette SEMPRE (risposta completata, errore HTTP o di rete, annullamento), nel punto in cui la chiamata finisce.
/// </summary>
/// <param name="ProviderKey">La chiave vera del provider («openai», «ollama»…), mai un valore fisso: un provider locale non si prezza come OpenAI.</param>
/// <param name="Model">Il modello richiesto (l'alias del listino).</param>
/// <param name="EffectiveModel">Il modello restituito dall'API (di norma la versione con la data); null se non c'è.</param>
/// <param name="Usage">Null se l'uso è assente (errore, annullamento, o risposta senza uso): non si stima mai.</param>
/// <param name="ResponseId">L'identificativo della risposta del fornitore.</param>
/// <param name="RequestId">L'identificativo della richiesta HTTP (header del fornitore), quello che chiede il supporto per una contestazione.</param>
/// <param name="Success">Vero se è arrivata una risposta completa.</param>
/// <param name="HttpStatus">Lo stato HTTP dell'errore; 0 se non c'è stata risposta (rete, timeout).</param>
/// <param name="ErrorCode">Codice breve dell'errore: <c>insufficient_quota</c>, <c>rate_limit</c>, <c>unauthorized</c>, <c>server_error</c>, <c>network</c>, <c>cancelled</c>…</param>
/// <param name="DurationMs">Durata della chiamata, dall'invio alla fine.</param>
/// <param name="ServiceTier">Il livello di servizio effettivo, se la risposta lo dice.</param>
/// <param name="Metadata">I metadati della richiesta (<see cref="AiRequestOptions.Metadata"/>): chiavi riservate <c>omni.client</c> e <c>omni.origin</c>.</param>
/// <param name="At">L'istante di FINE della chiamata, deciso dal provider (non l'ora in cui il sink scrive).</param>
public sealed record AiCallRecord(
    string ProviderKey,
    string Model,
    string? EffectiveModel,
    AiUsage? Usage,
    string? ResponseId,
    string? RequestId,
    bool Success,
    int? HttpStatus,
    string? ErrorCode,
    int DurationMs,
    string? ServiceTier,
    IReadOnlyDictionary<string, string>? Metadata,
    DateTimeOffset At);
