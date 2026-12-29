using System.Text.Json;
using System.Text.Json.Serialization;
using GECO.Omni.Abstractions;
using GECO.Omni.Cqs;
using Microsoft.Extensions.Logging;

namespace GECO.Omni.Cqs.Tools;

/// <summary>Argomenti dell'LLM per <see cref="GeneraFascicoloTool"/>. Nessuna proprietà TenantId — vedi <see cref="ScreeningAmlArgs"/>.</summary>
internal sealed record GeneraFascicoloArgs
{
    [JsonPropertyName("pratica_id")] public string? PraticaId { get; init; }
}

/// <summary>
/// Tool <c>genera_fascicolo</c>: assembla il fascicolo della pratica nel formato della coda di
/// destinazione (privato/NoiPA/INPS — FASE 7). Il <c>TenantId</c> viene sempre risolto da
/// <see cref="IAgenticContextProvider"/>.
/// </summary>
public sealed class GeneraFascicoloTool(
    IAgenticContextProvider contextProvider,
    ILogger<GeneraFascicoloTool> logger,
    IPraticaStore? praticaStore = null,
    IFascicoloBuilder? fascicoloBuilder = null,
    ICqsAuditTrail? auditTrail = null) : IAgentTool
{
    /// <summary>Nome del tool, deve corrispondere a <see cref="GetDefinition"/>.Name.</summary>
    public const string Name = "genera_fascicolo";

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
    public bool IsEnabled() => praticaStore is not null && fascicoloBuilder is not null;

    /// <inheritdoc/>
    public AiFunctionTool GetDefinition() => new()
    {
        Name = Name,
        Description =
            "Assembla il fascicolo della pratica nel formato della coda di destinazione (privato, " +
            "NoiPA o INPS a seconda della platea), a partire dai documenti e dai campi già estratti.",
        ParametersJson = ParametersJson,
        Strict = false,
    };

    /// <inheritdoc/>
    public async Task<ToolDispatchResult> ExecuteAsync(AiToolCall toolCall, CancellationToken ct = default)
    {
        if (praticaStore is null || fascicoloBuilder is null)
            return ErrorResult(toolCall.CallId, "La generazione del fascicolo non è configurata su questo host.");

        GeneraFascicoloArgs args;
        try
        {
            args = JsonSerializer.Deserialize<GeneraFascicoloArgs>(toolCall.ArgumentsJson, JsonOpts)
                ?? throw new InvalidOperationException("Deserializzazione ha restituito null.");
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "genera_fascicolo: argomenti non deserializzabili: {Args}", toolCall.ArgumentsJson);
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

            var risultato = await fascicoloBuilder.GeneraAsync(pratica, ct);

            using var fascicoloDoc = JsonDocument.Parse(risultato.ContenutoJson);

            await CqsAuditBestEffort.ChiamataToolAsync(
                auditTrail, logger, Name, args.PraticaId, $"Coda:{risultato.Coda}", ct);

            return new ToolDispatchResult(
                toolCall.CallId,
                Serialize(new
                {
                    tenant_id = tenantId,
                    coda = risultato.Coda,
                    documenti_inclusi = risultato.DocumentiInclusi,
                    fascicolo = fascicoloDoc.RootElement,
                }),
                new ToolCallLogEntry(
                    "cqs", args.PraticaId, ToolCallValidationStatus.Allowed, null,
                    risultato.DocumentiInclusi.Count, risultato.DocumentiInclusi.Count, null, null, ToolName: Name));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "genera_fascicolo fallito per il tenant '{TenantId}'.", tenantId);
            return ErrorResult(toolCall.CallId, ex.Message);
        }
    }

    private static ToolDispatchResult ErrorResult(string callId, string message) => new(
        callId, Serialize(new { error = message }),
        new ToolCallLogEntry("cqs", "", ToolCallValidationStatus.Blocked, message, null, null, null, message));

    private static string Serialize(object obj) => JsonSerializer.Serialize(obj, JsonOut);
}
