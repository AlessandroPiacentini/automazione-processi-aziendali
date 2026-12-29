using System.Text.Json;
using System.Text.Json.Serialization;
using GECO.Omni.Abstractions;
using GECO.Omni.Cqs;
using Microsoft.Extensions.Logging;

namespace GECO.Omni.Cqs.Tools;

/// <summary>
/// Argomenti dell'LLM per <see cref="ScreeningAmlTool"/>. <b>Nessuna proprietà TenantId</b>: un
/// eventuale <c>tenant_id</c> nel JSON prodotto dall'LLM non ha una proprietà corrispondente qui e
/// viene scartato in fase di deserializzazione, mai letto da nessun percorso di codice (difesa
/// strutturale, non solo convenzionale).
/// </summary>
internal sealed record ScreeningAmlArgs
{
    [JsonPropertyName("pratica_id")] public string? PraticaId { get; init; }
    [JsonPropertyName("cliente_id")] public string? ClienteId { get; init; }
    [JsonPropertyName("nominativo_completo")] public string? NominativoCompleto { get; init; }
}

/// <summary>
/// Tool <c>screening_aml</c>: esegue lo screening AML/PEP del cliente della pratica corrente. Il
/// <c>TenantId</c> viene sempre risolto da <see cref="IAgenticContextProvider"/>, mai dagli
/// argomenti dell'LLM (SECURITY — Confused Deputy, §5.4 del piano).
/// </summary>
public sealed class ScreeningAmlTool(
    IAgenticContextProvider contextProvider,
    ILogger<ScreeningAmlTool> logger,
    IAmlScreeningService? amlScreeningService = null,
    ICqsAuditTrail? auditTrail = null) : IAgentTool
{
    /// <summary>Nome del tool, deve corrispondere a <see cref="GetDefinition"/>.Name.</summary>
    public const string Name = "screening_aml";

    /// <inheritdoc/>
    public string ToolName => Name;

    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };
    private static readonly JsonSerializerOptions JsonOut = new() { WriteIndented = false };

    private const string ParametersJson = """
        {
          "type": "object",
          "properties": {
            "pratica_id": {
              "type": "string",
              "description": "Identificativo della pratica in istruttoria, per tracciare lo screening nell'audit trail della pratica."
            },
            "cliente_id": {
              "type": "string",
              "description": "Identificativo del cliente all'interno della pratica corrente."
            },
            "nominativo_completo": {
              "type": "string",
              "description": "Nome e cognome del cliente da verificare contro la lista di screening."
            }
          },
          "required": ["pratica_id", "cliente_id", "nominativo_completo"],
          "additionalProperties": false
        }
        """;

    /// <inheritdoc/>
    public bool IsEnabled() => amlScreeningService is not null;

    /// <inheritdoc/>
    public AiFunctionTool GetDefinition() => new()
    {
        Name = Name,
        Description =
            "Esegue lo screening AML/PEP del cliente della pratica corrente rispetto alla lista di " +
            "screening configurata (stub dimostrativo nel demo). Un match richiede sempre approvazione umana.",
        ParametersJson = ParametersJson,
        Strict = false,
    };

    /// <inheritdoc/>
    public async Task<ToolDispatchResult> ExecuteAsync(AiToolCall toolCall, CancellationToken ct = default)
    {
        if (amlScreeningService is null)
            return ErrorResult(toolCall.CallId, "Il servizio di screening AML non è configurato su questo host.");

        ScreeningAmlArgs args;
        try
        {
            args = JsonSerializer.Deserialize<ScreeningAmlArgs>(toolCall.ArgumentsJson, JsonOpts)
                ?? throw new InvalidOperationException("Deserializzazione ha restituito null.");
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "screening_aml: argomenti non deserializzabili: {Args}", toolCall.ArgumentsJson);
            return ErrorResult(toolCall.CallId, $"Argomenti non validi: {ex.Message}");
        }

        if (string.IsNullOrWhiteSpace(args.PraticaId) || string.IsNullOrWhiteSpace(args.ClienteId) || string.IsNullOrWhiteSpace(args.NominativoCompleto))
            return ErrorResult(toolCall.CallId, "I parametri 'pratica_id', 'cliente_id' e 'nominativo_completo' sono obbligatori.");

        // SECURITY: il TenantId proviene sempre dal contesto server-side, mai dagli argomenti
        // dell'LLM (Confused Deputy) — coerente con la regola critica del framework.
        var userCtx = await contextProvider.GetUserContextAsync();
        var tenantId = userCtx?.TenantId;
        if (string.IsNullOrWhiteSpace(tenantId))
            return ErrorResult(toolCall.CallId, "Nessun contesto tenant disponibile per questa richiesta.");

        try
        {
            var esito = await amlScreeningService.VerificaAsync(args.ClienteId, args.NominativoCompleto, ct);

            await CqsAuditBestEffort.ChiamataToolAsync(
                auditTrail, logger, Name, args.PraticaId, esito.Match ? $"Match:{esito.Livello}" : "NessunMatch", ct);

            return new ToolDispatchResult(
                toolCall.CallId,
                Serialize(new
                {
                    tenant_id = tenantId,
                    match = esito.Match,
                    motivo_match = esito.MotivoMatch,
                    livello = esito.Livello.ToString(),
                }),
                new ToolCallLogEntry(
                    "cqs", args.ClienteId, ToolCallValidationStatus.Allowed, null,
                    null, null, null, null, ToolName: Name),
                // Sospensione condizionata all'esito (FASE 10): un match richiede sempre approvazione
                // umana esplicita (misure rafforzate); nessun match, nessuna sospensione — non è più
                // il nome del tool a decidere (CqsToolExecutionStrategy), ma il suo risultato, l'unico
                // modo per non fermare ogni pratica al primo turno indipendentemente dall'esito.
                RequestsSuspension: esito.Match);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "screening_aml fallito per il tenant '{TenantId}'.", tenantId);
            return ErrorResult(toolCall.CallId, ex.Message);
        }
    }

    private static ToolDispatchResult ErrorResult(string callId, string message) => new(
        callId, Serialize(new { error = message }),
        new ToolCallLogEntry("cqs", "", ToolCallValidationStatus.Blocked, message, null, null, null, message));

    private static string Serialize(object obj) => JsonSerializer.Serialize(obj, JsonOut);
}
