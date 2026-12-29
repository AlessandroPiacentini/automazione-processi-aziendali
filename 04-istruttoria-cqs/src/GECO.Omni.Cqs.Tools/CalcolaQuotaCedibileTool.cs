using System.Text.Json;
using System.Text.Json.Serialization;
using GECO.Omni.Abstractions;
using GECO.Omni.Cqs;
using Microsoft.Extensions.Logging;

namespace GECO.Omni.Cqs.Tools;

/// <summary>
/// Argomenti dell'LLM per <see cref="CalcolaQuotaCedibileTool"/>. Nessuna proprietà TenantId né
/// Platea — la platea è un fatto di dominio già noto dalla pratica salvata, mai un argomento LLM.
/// </summary>
internal sealed record CalcolaQuotaCedibileArgs
{
    [JsonPropertyName("pratica_id")] public string? PraticaId { get; init; }
    [JsonPropertyName("netto_mensile")] public decimal? NettoMensile { get; init; }
    [JsonPropertyName("durata_mesi")] public int? DurataMesi { get; init; }
    [JsonPropertyName("tasso_annuo_nominale")] public decimal? TassoAnnuoNominale { get; init; }
    [JsonPropertyName("tfr_maturato")] public decimal? TfrMaturato { get; init; }
    [JsonPropertyName("cessioni_o_deleghe_in_corso")] public decimal? CessioniODelegheInCorso { get; init; }
}

/// <summary>
/// Tool <c>calcola_quota_cedibile</c>: esegue il calcolo deterministico della quota cedibile
/// (FASE 2.2) e restituisce ogni passaggio ispezionabile. Nessuna dipendenza da un LLM per il
/// calcolo in sé. Il <c>TenantId</c> viene sempre risolto da <see cref="IAgenticContextProvider"/>.
/// </summary>
public sealed class CalcolaQuotaCedibileTool(
    IAgenticContextProvider contextProvider,
    ILogger<CalcolaQuotaCedibileTool> logger,
    IPraticaStore? praticaStore = null,
    IQuotaCedibileCalculator? calculator = null,
    ICqsAuditTrail? auditTrail = null) : IAgentTool
{
    /// <summary>Nome del tool, deve corrispondere a <see cref="GetDefinition"/>.Name.</summary>
    public const string Name = "calcola_quota_cedibile";

    /// <inheritdoc/>
    public string ToolName => Name;

    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };
    private static readonly JsonSerializerOptions JsonOut = new() { WriteIndented = false };

    private const string ParametersJson = """
        {
          "type": "object",
          "properties": {
            "pratica_id": { "type": "string", "description": "Identificativo della pratica in istruttoria (determina la platea)." },
            "netto_mensile": { "type": "number", "description": "Netto mensile del cliente (stipendio o pensione)." },
            "durata_mesi": { "type": "integer", "description": "Durata del piano in mesi, massimo 120." },
            "tasso_annuo_nominale": { "type": "number", "description": "Tasso annuo nominale, es. 0.08 per l'8%." },
            "tfr_maturato": { "type": "number", "description": "TFR maturato dal cliente (0 se non dipendente privato)." },
            "cessioni_o_deleghe_in_corso": { "type": "number", "description": "Rata mensile già impegnata da altre cessioni/deleghe attive (0 se nessuna)." }
          },
          "required": ["pratica_id", "netto_mensile", "durata_mesi", "tasso_annuo_nominale", "tfr_maturato", "cessioni_o_deleghe_in_corso"],
          "additionalProperties": false
        }
        """;

    /// <inheritdoc/>
    public bool IsEnabled() => praticaStore is not null && calculator is not null;

    /// <inheritdoc/>
    public AiFunctionTool GetDefinition() => new()
    {
        Name = Name,
        Description =
            "Calcola la quota cedibile in modo deterministico (rata 1/5, cumulo 2/5, vincolo TFR, " +
            "quota minima vitale) e restituisce ogni passaggio del calcolo, ispezionabile. La proposta " +
            "di delibera che ne deriva richiede sempre approvazione umana esplicita.",
        ParametersJson = ParametersJson,
        Strict = false,
    };

    /// <inheritdoc/>
    public async Task<ToolDispatchResult> ExecuteAsync(AiToolCall toolCall, CancellationToken ct = default)
    {
        if (praticaStore is null || calculator is null)
            return ErrorResult(toolCall.CallId, "Il calcolo della quota cedibile non è configurato su questo host.");

        CalcolaQuotaCedibileArgs args;
        try
        {
            args = JsonSerializer.Deserialize<CalcolaQuotaCedibileArgs>(toolCall.ArgumentsJson, JsonOpts)
                ?? throw new InvalidOperationException("Deserializzazione ha restituito null.");
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "calcola_quota_cedibile: argomenti non deserializzabili: {Args}", toolCall.ArgumentsJson);
            return ErrorResult(toolCall.CallId, $"Argomenti non validi: {ex.Message}");
        }

        if (string.IsNullOrWhiteSpace(args.PraticaId) || args.NettoMensile is null || args.DurataMesi is null ||
            args.TassoAnnuoNominale is null || args.TfrMaturato is null || args.CessioniODelegheInCorso is null)
        {
            return ErrorResult(toolCall.CallId, "Tutti i parametri sono obbligatori.");
        }

        // SECURITY: il TenantId proviene sempre dal contesto server-side, mai dagli argomenti dell'LLM.
        var userCtx = await contextProvider.GetUserContextAsync();
        var tenantId = userCtx?.TenantId;
        if (string.IsNullOrWhiteSpace(tenantId))
            return ErrorResult(toolCall.CallId, "Nessun contesto tenant disponibile per questa richiesta.");

        try
        {
            var pratica = await praticaStore.GetAsync(tenantId, args.PraticaId, ct);
            if (pratica is null)
                return ErrorResult(toolCall.CallId, $"Pratica '{args.PraticaId}' non trovata.");

            // La platea è un fatto di dominio già noto dalla pratica salvata: mai un argomento LLM.
            var request = new QuotaCedibileRequest(
                args.NettoMensile.Value, args.DurataMesi.Value, args.TassoAnnuoNominale.Value,
                args.TfrMaturato.Value, args.CessioniODelegheInCorso.Value, pratica.Platea);

            QuotaCedibileResult risultato;
            try
            {
                risultato = calculator.Calcola(request);
            }
            catch (CqsDomainException ex)
            {
                return ErrorResult(toolCall.CallId, ex.Message);
            }

            // Formato invariante: l'esito finisce nell'audit trail, che non deve dipendere dalla locale del server.
            await CqsAuditBestEffort.ChiamataToolAsync(
                auditTrail, logger, Name, args.PraticaId,
                $"QuotaResidua:{risultato.QuotaResidua.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)}", ct);

            return new ToolDispatchResult(
                toolCall.CallId,
                Serialize(new
                {
                    tenant_id = tenantId,
                    rata_massima = risultato.RataMassima,
                    importo_erogabile_stimato = risultato.ImportoErogabileStimato,
                    quota_gia_impegnata = risultato.QuotaGiaImpegnata,
                    quota_residua = risultato.QuotaResidua,
                    vincolo_tfr_attivo = risultato.VincoloTfrAttivo,
                    tfr_minimo_residuo = risultato.TfrMinimoResiduo,
                    passaggi = risultato.Passaggi.Select(p => new { p.Nome, p.Descrizione, p.Valore }),
                    motivazioni = risultato.Motivazioni,
                }),
                new ToolCallLogEntry(
                    "cqs", args.PraticaId, ToolCallValidationStatus.Allowed, null,
                    null, null, null, null, ToolName: Name));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "calcola_quota_cedibile fallito per il tenant '{TenantId}'.", tenantId);
            return ErrorResult(toolCall.CallId, ex.Message);
        }
    }

    private static ToolDispatchResult ErrorResult(string callId, string message) => new(
        callId, Serialize(new { error = message }),
        new ToolCallLogEntry("cqs", "", ToolCallValidationStatus.Blocked, message, null, null, null, message));

    private static string Serialize(object obj) => JsonSerializer.Serialize(obj, JsonOut);
}
