using System.Text.Json;
using System.Text.Json.Serialization;
using GECO.Omni.Abstractions;
using GECO.Omni.Cqs;
using Microsoft.Extensions.Logging;

namespace GECO.Omni.Cqs.Tools;

/// <summary>Argomenti dell'LLM per <see cref="VerificaCompletezzaTool"/>. Nessuna proprietà TenantId — vedi <see cref="ScreeningAmlArgs"/>.</summary>
internal sealed record VerificaCompletezzaArgs
{
    [JsonPropertyName("pratica_id")] public string? PraticaId { get; init; }
}

/// <summary>
/// Tool <c>verifica_completezza</c>: confronta i documenti presenti nella pratica con la checklist
/// obbligatoria della sua platea e genera la richiesta di integrazione se manca qualcosa (FASE 2.3).
/// Il <c>TenantId</c> viene sempre risolto da <see cref="IAgenticContextProvider"/>.
/// </summary>
public sealed class VerificaCompletezzaTool(
    IAgenticContextProvider contextProvider,
    ILogger<VerificaCompletezzaTool> logger,
    IPraticaStore? praticaStore = null,
    ICompletenessChecker? completenessChecker = null,
    ICqsAuditTrail? auditTrail = null) : IAgentTool
{
    /// <summary>Nome del tool, deve corrispondere a <see cref="GetDefinition"/>.Name.</summary>
    public const string Name = "verifica_completezza";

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
    public bool IsEnabled() => praticaStore is not null && completenessChecker is not null;

    /// <inheritdoc/>
    public AiFunctionTool GetDefinition() => new()
    {
        Name = Name,
        Description =
            "Verifica se la pratica ha tutti i documenti obbligatori per la sua platea. Se manca " +
            "qualcosa, restituisce anche il testo pronto per la richiesta di integrazione al cliente.",
        ParametersJson = ParametersJson,
        Strict = false,
    };

    /// <inheritdoc/>
    public async Task<ToolDispatchResult> ExecuteAsync(AiToolCall toolCall, CancellationToken ct = default)
    {
        if (praticaStore is null || completenessChecker is null)
            return ErrorResult(toolCall.CallId, "Il controllo di completezza non è configurato su questo host.");

        VerificaCompletezzaArgs args;
        try
        {
            args = JsonSerializer.Deserialize<VerificaCompletezzaArgs>(toolCall.ArgumentsJson, JsonOpts)
                ?? throw new InvalidOperationException("Deserializzazione ha restituito null.");
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "verifica_completezza: argomenti non deserializzabili: {Args}", toolCall.ArgumentsJson);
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

            var esito = completenessChecker.Verifica(pratica);

            // R5 Parte B: l'elenco puntuale dei
            // mancanti nell'audit, non solo il conteggio — "Mancanti:2" da solo non dice quali
            // documenti, un umano che rilegge l'audit trail deve saperlo senza rieseguire il tool.
            var esitoAudit = esito.Completa ? "Completa" : $"Mancanti:{string.Join(",", esito.Mancanti)}";
            await CqsAuditBestEffort.ChiamataToolAsync(auditTrail, logger, Name, args.PraticaId, esitoAudit, ct);

            return new ToolDispatchResult(
                toolCall.CallId,
                Serialize(new
                {
                    tenant_id = tenantId,
                    completa = esito.Completa,
                    mancanti = esito.Mancanti.Select(m => m.ToString()),
                    richiesta_integrazione_testo = esito.RichiestaIntegrazioneTesto,
                }),
                new ToolCallLogEntry(
                    "cqs", args.PraticaId, ToolCallValidationStatus.Allowed, null,
                    esito.Mancanti.Count, esito.Mancanti.Count, null, null, ToolName: Name),
                // R5 Parte B: pratica incompleta → sospensione (stesso pattern di ScreeningAmlTool/
                // EstraiDocumentoTool, che condizionano RequestsSuspension al proprio esito). Prima
                // d'ora il testo della richiesta di integrazione tornava come dato inerte: l'LLM era
                // solo istruito dal prompt a chiamare ask_user_question di sua iniziativa, nessun
                // gate lo imponeva. Ora l'orchestratore sospende il run indipendentemente da cosa
                // decide il modello — l'invio della richiesta al cliente richiede sempre conferma
                // umana esplicita, non è più una scelta discrezionale dell'LLM.
                RequestsSuspension: !esito.Completa);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "verifica_completezza fallito per il tenant '{TenantId}'.", tenantId);
            return ErrorResult(toolCall.CallId, ex.Message);
        }
    }

    private static ToolDispatchResult ErrorResult(string callId, string message) => new(
        callId, Serialize(new { error = message }),
        new ToolCallLogEntry("cqs", "", ToolCallValidationStatus.Blocked, message, null, null, null, message));

    private static string Serialize(object obj) => JsonSerializer.Serialize(obj, JsonOut);
}
