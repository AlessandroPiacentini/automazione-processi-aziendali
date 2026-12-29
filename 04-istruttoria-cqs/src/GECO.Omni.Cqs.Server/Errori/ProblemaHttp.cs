namespace GECO.Omni.Cqs.Server.Errori;

/// <summary>
/// Costruisce risposte <c>application/problem+json</c> (RFC 9457, docs/architettura/api-integrazione.md §2): <c>type</c>,
/// <c>title</c>, <c>status</c>, <c>detail</c>, <c>instance</c>, più un <c>codice</c> applicativo stabile
/// (es. <c>PRATICA_NON_MODIFICABILE</c>) — mai stack trace, mai dati personali nel messaggio.
/// </summary>
public static class ProblemaHttp
{
    public static IResult Risultato(int status, string codice, string dettaglio, string? istanza = null) =>
        Results.Problem(
            statusCode: status,
            title: TitoloPer(status),
            detail: dettaglio,
            instance: istanza,
            extensions: new Dictionary<string, object?> { ["codice"] = codice });

    private static string TitoloPer(int status) => status switch
    {
        StatusCodes.Status400BadRequest => "Richiesta non valida",
        StatusCodes.Status401Unauthorized => "Non autenticato",
        StatusCodes.Status403Forbidden => "Non autorizzato",
        StatusCodes.Status404NotFound => "Non trovato",
        StatusCodes.Status409Conflict => "Conflitto",
        StatusCodes.Status412PreconditionFailed => "Precondizione non soddisfatta",
        StatusCodes.Status413PayloadTooLarge => "Corpo della richiesta troppo grande",
        StatusCodes.Status422UnprocessableEntity => "Entità non processabile",
        StatusCodes.Status429TooManyRequests => "Troppe richieste",
        _ => "Errore",
    };
}

/// <summary>Codici applicativi stabili (docs/architettura/api-integrazione.md §2) — un client può ramificare su questi senza fare pattern matching sul testo del messaggio.</summary>
public static class CodiceErrore
{
    public const string TenantIdNelCorpo = "TENANT_ID_NEL_CORPO";
    public const string PraticaNonTrovata = "PRATICA_NON_TROVATA";
    public const string PraticaNonModificabile = "PRATICA_NON_MODIFICABILE";
    public const string DocumentoNonTrovato = "DOCUMENTO_NON_TROVATO";
    public const string DefinizioneNonTrovata = "DEFINIZIONE_NON_TROVATA";
    public const string IstruttoriaGiaInCorso = "ISTRUTTORIA_GIA_IN_CORSO";
    public const string EsecuzioneNonTrovata = "ESECUZIONE_NON_TROVATA";
    public const string EsitoNonDisponibile = "ESITO_NON_DISPONIBILE";
    public const string IdempotencyKeyMancante = "IDEMPOTENCY_KEY_MANCANTE";
    public const string IdempotencyKeyConflitto = "IDEMPOTENCY_KEY_CONFLITTO";
    public const string ConflittoConcorrenza = "CONFLITTO_CONCORRENZA";
    public const string CorpoNonValido = "CORPO_NON_VALIDO";
    public const string MotivazioneObbligatoria = "MOTIVAZIONE_OBBLIGATORIA";
    public const string PraticaNonInRevisione = "PRATICA_NON_IN_REVISIONE";
    public const string EsitoDecisioneNonValido = "ESITO_DECISIONE_NON_VALIDO";
    public const string VerificaRafforzataSoloApprovatore = "VERIFICA_RAFFORZATA_SOLO_APPROVATORE";
    public const string NessunEsitoDaDecidere = "NESSUN_ESITO_DA_DECIDERE";
}
