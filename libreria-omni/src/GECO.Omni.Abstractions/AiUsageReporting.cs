namespace GECO.Omni.Abstractions;

/// <summary>
/// Come un provider consegna una chiamata al sink: una sola regola, uguale per OpenAI, Chat Completions, Anthropic e Ollama.
/// Il sink si invoca senza attenderlo ma la sua eccezione non resta inosservata; un fallimento del sink non fa mai fallire la chiamata.
/// </summary>
public static class AiUsageReporting
{
    /// <summary>Consegna il record al sink (se c'è), nello stesso flusso, senza attenderlo e senza mai lanciare.</summary>
    public static void Report(IAiUsageSink? sink, AiCallRecord record)
    {
        if (sink is null) return;
        try { _ = Osserva(sink.RecordAsync(record)); }
        catch (Exception) { /* un sink che lancia in modo sincrono non deve far fallire la chiamata */ }
    }

    private static async Task Osserva(Task t)
    {
        try { await t.ConfigureAwait(false); }
        catch (Exception) { /* il sink non deve lanciare: se lo fa, la chiamata è già finita */ }
    }

    /// <summary>Il record di una chiamata riuscita.</summary>
    public static AiCallRecord Success(
        string providerKey, string model, string? effectiveModel, AiUsage? usage, string? responseId, string? requestId,
        string? serviceTier, IReadOnlyDictionary<string, string>? metadata, DateTimeOffset start) =>
        new(providerKey, model, effectiveModel, usage, responseId, requestId, Success: true, HttpStatus: null, ErrorCode: null,
            DurationMs: Elapsed(start), serviceTier, metadata, At: TimeProvider.System.GetUtcNow());

    /// <summary>Il record di una chiamata fallita. L'uso manca sempre: non si inventa.</summary>
    public static AiCallRecord Failure(
        string providerKey, string model, Exception errore, IReadOnlyDictionary<string, string>? metadata, DateTimeOffset start)
    {
        var (stato, codice) = errore switch
        {
            AiHttpException h => (h.Status, ErrorCodeOf(h.Status, h.Message)),
            OperationCanceledException => ((int?)null, "cancelled"),
            _ => ((int?)null, "error"),
        };
        return new(providerKey, model, EffectiveModel: null, Usage: null, ResponseId: null, RequestId: null, Success: false,
            HttpStatus: stato, ErrorCode: codice, DurationMs: Elapsed(start), ServiceTier: null, metadata, At: TimeProvider.System.GetUtcNow());
    }

    /// <summary>
    /// Il record di una chiamata partita e mai arrivata in fondo (un flusso annullato a metà): lascia la traccia che la chiamata c'è stata e
    /// che la spesa è sconosciuta, senza inventare token.
    /// </summary>
    public static AiCallRecord Cancelled(
        string providerKey, string model, IReadOnlyDictionary<string, string>? metadata, DateTimeOffset start) =>
        new(providerKey, model, EffectiveModel: null, Usage: null, ResponseId: null, RequestId: null, Success: false,
            HttpStatus: null, ErrorCode: "cancelled", DurationMs: Elapsed(start), ServiceTier: null, metadata, At: TimeProvider.System.GetUtcNow());

    /// <summary>Un codice breve dallo stato HTTP e dal messaggio: 429 con «insufficient_quota» è il credito esaurito, non un limite di frequenza.</summary>
    public static string ErrorCodeOf(int status, string? message) => status switch
    {
        0 => "network",
        429 => message?.Contains("insufficient_quota", StringComparison.OrdinalIgnoreCase) == true ? "insufficient_quota" : "rate_limit",
        401 or 403 => "unauthorized",
        408 => "timeout",
        >= 500 => "server_error",
        _ => $"http_{status}",
    };

    private static int Elapsed(DateTimeOffset start) => (int)Math.Max(0, (TimeProvider.System.GetUtcNow() - start).TotalMilliseconds);
}
