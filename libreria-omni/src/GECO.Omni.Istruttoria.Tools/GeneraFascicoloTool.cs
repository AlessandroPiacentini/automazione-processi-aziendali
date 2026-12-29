using System.Text.Json;
using System.Text.Json.Serialization;
using GECO.Omni.Abstractions;
using Microsoft.Extensions.Logging;

namespace GECO.Omni.Istruttoria.Tools;

/// <summary>Argomenti dell'LLM per <see cref="GeneraFascicoloTool"/>.</summary>
internal sealed record GeneraFascicoloArgs
{
    [JsonPropertyName("pratica_id")] public string? PraticaId { get; init; }
}

/// <summary>
/// Tool <c>genera_fascicolo</c>: assembla il fascicolo finale (documenti + campi estratti, con
/// provenienza e confidenza) come JSON strutturato. Equivalente generico di <c>GeneraFascicoloTool</c>
/// (Cqs.Tools). <b>Sospende sempre</b> (<c>RequestsSuspension: true</c> incondizionato): è l'ultimo
/// passo prima della proposta di delibera — lo stesso principio del cablato
/// (<c>CqsToolExecutionStrategy.ToolNamesCritici</c>, che include solo <c>genera_fascicolo</c> proprio
/// perché è l'unico gate che non deve mai essere bypassabile qualunque sia l'esito dei controlli
/// precedenti), qui espresso direttamente nel tool invece che in una strategia separata.
/// </summary>
public sealed class GeneraFascicoloTool(
    IAgenticContextProvider contextProvider,
    ILogger<GeneraFascicoloTool> logger,
    IPraticaGenericaStore? praticaStore = null) : IAgentTool
{
    /// <summary>Nome del tool, deve corrispondere a <see cref="GetDefinition"/>.Name.</summary>
    public const string Name = "genera_fascicolo";

    /// <inheritdoc />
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

    /// <inheritdoc />
    public bool IsEnabled() => praticaStore is not null;

    /// <inheritdoc />
    public AiFunctionTool GetDefinition() => new()
    {
        Name = Name,
        Description = "Assembla il fascicolo finale della pratica (documenti, campi estratti, provenienza) come JSON. Richiede sempre approvazione umana prima di procedere.",
        ParametersJson = ParametersJson,
        Strict = false,
    };

    /// <inheritdoc />
    public async Task<ToolDispatchResult> ExecuteAsync(AiToolCall toolCall, CancellationToken ct = default)
    {
        if (praticaStore is null)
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

        var userCtx = await contextProvider.GetUserContextAsync();
        var tenantId = userCtx?.TenantId;
        if (string.IsNullOrWhiteSpace(tenantId))
            return ErrorResult(toolCall.CallId, "Nessun contesto tenant disponibile per questa richiesta.");

        try
        {
            var pratica = await praticaStore.GetAsync(tenantId, args.PraticaId, ct);
            if (pratica is null)
                return ErrorResult(toolCall.CallId, $"Pratica '{args.PraticaId}' non trovata.");

            var fascicolo = new
            {
                pratica_id = pratica.Id,
                definizione_id = pratica.DefinizioneId,
                variante = pratica.Variante,
                documenti = pratica.Documenti.Select(d => new
                {
                    d.Id,
                    tipo_documento_id = d.TipoDocumentoId,
                    campi = d.Campi.Select(c => new { c.Nome, c.Valore, c.Confidence, c.Nota, documento_fonte_id = c.Provenienza.DocumentoId }),
                }),
            };

            return new ToolDispatchResult(
                toolCall.CallId,
                Serialize(new { tenant_id = tenantId, fascicolo }),
                new ToolCallLogEntry("istruttoria", args.PraticaId, ToolCallValidationStatus.Allowed, null, pratica.Documenti.Count, pratica.Documenti.Count, null, null, ToolName: Name),
                RequestsSuspension: true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "genera_fascicolo fallito per il tenant '{TenantId}'.", tenantId);
            return ErrorResult(toolCall.CallId, ex.Message);
        }
    }

    private static ToolDispatchResult ErrorResult(string callId, string message) => new(
        callId, Serialize(new { error = message }),
        new ToolCallLogEntry("istruttoria", "", ToolCallValidationStatus.Blocked, message, null, null, null, message, ToolName: Name));

    private static string Serialize(object obj) => JsonSerializer.Serialize(obj, JsonOut);
}
