using System.Text.Json;
using System.Text.Json.Serialization;
using GECO.Omni.Abstractions;
using GECO.Omni.Cqs;
using Microsoft.Extensions.Logging;

namespace GECO.Omni.Cqs.Tools;

/// <summary>Argomenti dell'LLM per <see cref="ValutaCoerenzaTool"/>. Nessuna proprietà TenantId — vedi <see cref="ScreeningAmlArgs"/>.</summary>
internal sealed record ValutaCoerenzaArgs
{
    [JsonPropertyName("pratica_id")] public string? PraticaId { get; init; }
}

/// <summary>
/// Tool <c>valuta_coerenza</c>: gate di coerenza documentale AI-as-a-judge (FASE 4.4). Un esito non
/// coerente blocca l'avanzamento della pratica — questo tool non decide da solo il credito, prepara
/// e segnala.
/// </summary>
public sealed class ValutaCoerenzaTool(
    IAgenticContextProvider contextProvider,
    ILogger<ValutaCoerenzaTool> logger,
    IPraticaStore? praticaStore = null,
    ICoerenzaDocumentaleGate? coerenzaGate = null,
    ICqsAuditTrail? auditTrail = null) : IAgentTool
{
    /// <summary>Nome del tool, deve corrispondere a <see cref="GetDefinition"/>.Name.</summary>
    public const string Name = "valuta_coerenza";

    /// <summary>
    /// Identificativo della rubrica Judge applicata, duplicato da <c>CoerenzaDocumentaleGate.RubricId</c>
    /// (<c>Cqs.Core</c>) — questo pacchetto è ports-only e non può referenziarlo. Deve restare
    /// allineato a <c>rubrics/cqs-coerenza-documentale/1.0.0.json</c>.
    /// </summary>
    private const string RubricId = "cqs-coerenza-documentale";

    /// <inheritdoc/>
    public string ToolName => Name;

    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };
    private static readonly JsonSerializerOptions JsonOut = new() { WriteIndented = false };

    private const string ParametersJson = """
        {
          "type": "object",
          "properties": {
            "pratica_id": { "type": "string", "description": "Identificativo della pratica in istruttoria." }
          },
          "required": ["pratica_id"],
          "additionalProperties": false
        }
        """;

    /// <inheritdoc/>
    public bool IsEnabled() => praticaStore is not null && coerenzaGate is not null;

    /// <inheritdoc/>
    public AiFunctionTool GetDefinition() => new()
    {
        Name = Name,
        Description =
            "Valuta la coerenza documentale della pratica (reddito CU/busta/OBIS-M, anagrafica, " +
            "quota cedibile, segnali di alterazione) tramite AI-as-a-judge. Un esito non coerente " +
            "blocca l'avanzamento della pratica.",
        ParametersJson = ParametersJson,
        Strict = false,
    };

    /// <inheritdoc/>
    public async Task<ToolDispatchResult> ExecuteAsync(AiToolCall toolCall, CancellationToken ct = default)
    {
        if (praticaStore is null || coerenzaGate is null)
            return ErrorResult(toolCall.CallId, "Il gate di coerenza documentale non è configurato su questo host.");

        ValutaCoerenzaArgs args;
        try
        {
            args = JsonSerializer.Deserialize<ValutaCoerenzaArgs>(toolCall.ArgumentsJson, JsonOpts)
                ?? throw new InvalidOperationException("Deserializzazione ha restituito null.");
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "valuta_coerenza: argomenti non deserializzabili: {Args}", toolCall.ArgumentsJson);
            return ErrorResult(toolCall.CallId, $"Argomenti non validi: {ex.Message}");
        }

        if (string.IsNullOrWhiteSpace(args.PraticaId))
            return ErrorResult(toolCall.CallId, "Il parametro 'pratica_id' è obbligatorio.");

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

            var esito = await coerenzaGate.ValutaAsync(pratica, ct);

            await CqsAuditBestEffort.VerdettoJudgeAsync(
                auditTrail, logger, Name, args.PraticaId, RubricId, esito.Coerente ? "Pass" : "Gate", ct);

            return new ToolDispatchResult(
                toolCall.CallId,
                Serialize(new
                {
                    tenant_id = tenantId,
                    coerente = esito.Coerente,
                    incongruenze = esito.Incongruenze,
                    motivazioni = esito.Motivazioni,
                }),
                new ToolCallLogEntry(
                    "cqs", args.PraticaId, ToolCallValidationStatus.Allowed, null,
                    null, null, null, null, ToolName: Name));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "valuta_coerenza fallito per il tenant '{TenantId}'.", tenantId);
            return ErrorResult(toolCall.CallId, ex.Message);
        }
    }

    private static ToolDispatchResult ErrorResult(string callId, string message) => new(
        callId, Serialize(new { error = message }),
        new ToolCallLogEntry("cqs", "", ToolCallValidationStatus.Blocked, message, null, null, null, message));

    private static string Serialize(object obj) => JsonSerializer.Serialize(obj, JsonOut);
}
