using System.Text.Json;
using System.Text.Json.Serialization;
using GECO.Omni.Abstractions;
using Microsoft.Extensions.Logging;

namespace GECO.Omni.Istruttoria.Tools;

/// <summary>Argomenti dell'LLM per <see cref="ScreeningAmlTool"/>. Nessuna proprietà per il nominativo: viene sempre composto server-side dai campi già estratti della pratica (<c>aml.campo_soggetto</c>), mai da un'affermazione dell'LLM — stesso principio del <c>TenantId</c>.</summary>
internal sealed record ScreeningAmlArgs
{
    [JsonPropertyName("pratica_id")] public string? PraticaId { get; init; }
    [JsonPropertyName("cliente_id")] public string? ClienteId { get; init; }
}

/// <summary>
/// Tool <c>screening_aml</c>: esegue lo
/// screening AML/PEP del soggetto della pratica corrente. Equivalente generico di
/// <c>ScreeningAmlTool</c> (Cqs.Tools), ma il nominativo non è un argomento dell'LLM: è composto dai
/// campi della pratica dichiarati in <c>aml.campo_soggetto</c> (uno o più nomi di campo separati da
/// virgola — es. <c>"Nome, Cognome"</c> — concatenati con uno spazio nell'ordine dichiarato).
/// **Disabilitato per costruzione se <c>aml.attivo</c> è <c>false</c>**: l'host (composition root,
/// <c>App.IstruttoriaDemoWeb/Demo/DemoRuntime.cs</c>) non deve registrare questo tool nel profilo
/// agente in quel caso — lo stesso principio di V18 (un nodo di pipeline per una capacità inattiva
/// non deve poter avanzare). **F2.3 (22/09):** guscio sottile — parsing argomenti →
/// <see cref="PassoAml"/> → serializzazione.
/// </summary>
public sealed class ScreeningAmlTool(
    IAgenticContextProvider contextProvider,
    ILogger<ScreeningAmlTool> logger,
    IDefinizioneContextProvider? definizioneContext = null,
    IPraticaGenericaStore? praticaStore = null,
    IAmlScreeningGenerico? amlScreeningService = null) : IAgentTool
{
    /// <summary>Nome del tool, deve corrispondere a <see cref="GetDefinition"/>.Name.</summary>
    public const string Name = "screening_aml";

    /// <inheritdoc />
    public string ToolName => Name;

    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };
    private static readonly JsonSerializerOptions JsonOut = new() { WriteIndented = false };

    private const string ParametersJson = """
        {
          "type": "object",
          "properties": {
            "pratica_id": { "type": "string", "description": "Identificativo della pratica in istruttoria." },
            "cliente_id": { "type": "string", "description": "Identificativo del cliente all'interno della pratica corrente, per tracciare lo screening." }
          },
          "required": ["pratica_id", "cliente_id"],
          "additionalProperties": false
        }
        """;

    /// <inheritdoc />
    public bool IsEnabled() => definizioneContext is not null && praticaStore is not null && amlScreeningService is not null;

    /// <inheritdoc />
    public AiFunctionTool GetDefinition() => new()
    {
        Name = Name,
        Description = "Esegue lo screening AML/PEP del soggetto della pratica corrente (nominativo composto automaticamente dai campi già estratti). Un match richiede sempre approvazione umana.",
        ParametersJson = ParametersJson,
        Strict = false,
    };

    /// <inheritdoc />
    public async Task<ToolDispatchResult> ExecuteAsync(AiToolCall toolCall, CancellationToken ct = default)
    {
        if (definizioneContext is null || praticaStore is null || amlScreeningService is null)
            return ErrorResult(toolCall.CallId, "Lo screening AML non è configurato su questo host.");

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

        if (string.IsNullOrWhiteSpace(args.PraticaId) || string.IsNullOrWhiteSpace(args.ClienteId))
            return ErrorResult(toolCall.CallId, "I parametri 'pratica_id' e 'cliente_id' sono obbligatori.");

        var userCtx = await contextProvider.GetUserContextAsync();
        var tenantId = userCtx?.TenantId;
        if (string.IsNullOrWhiteSpace(tenantId))
            return ErrorResult(toolCall.CallId, "Nessun contesto tenant disponibile per questa richiesta.");

        try
        {
            var pratica = await praticaStore.GetAsync(tenantId, args.PraticaId, ct);
            if (pratica is null)
                return ErrorResult(toolCall.CallId, $"Pratica '{args.PraticaId}' non trovata.");

            var definizione = await definizioneContext.GetDefinizioneAttivaAsync(ct);
            var esito = await new PassoAml(amlScreeningService).EseguiAsync(args.ClienteId, pratica, definizione, ct);

            return new ToolDispatchResult(
                toolCall.CallId,
                Serialize(new
                {
                    tenant_id = tenantId,
                    match = esito.Match,
                    motivo_match = esito.MotivoMatch,
                    livello = esito.Livello,
                }),
                new ToolCallLogEntry("istruttoria", args.PraticaId, ToolCallValidationStatus.Allowed, null, null, null, null, null, ToolName: Name),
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
        new ToolCallLogEntry("istruttoria", "", ToolCallValidationStatus.Blocked, message, null, null, null, message, ToolName: Name));

    private static string Serialize(object obj) => JsonSerializer.Serialize(obj, JsonOut);
}
