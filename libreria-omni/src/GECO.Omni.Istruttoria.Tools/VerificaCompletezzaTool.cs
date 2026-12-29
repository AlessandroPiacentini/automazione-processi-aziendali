using System.Text.Json;
using System.Text.Json.Serialization;
using GECO.Omni.Abstractions;
using Microsoft.Extensions.Logging;

namespace GECO.Omni.Istruttoria.Tools;

/// <summary>Argomenti dell'LLM per <see cref="VerificaCompletezzaTool"/>.</summary>
internal sealed record VerificaCompletezzaArgs
{
    [JsonPropertyName("pratica_id")] public string? PraticaId { get; init; }
}

/// <summary>
/// Tool <c>verifica_completezza</c>: confronta i documenti presenti nella pratica con la checklist
/// della sua variante (comuni ∪ per-variante) e genera la richiesta di integrazione se manca
/// qualcosa. Equivalente generico di <c>VerificaCompletezzaTool</c> (Cqs.Tools). **F2.3 (22/09):**
/// guscio sottile — parsing argomenti → <see cref="PassoCompletezza"/> → serializzazione; il motore
/// stesso (<c>DefinizioneCompletenessChecker</c>) resta una funzione pura, chiamata dal passo.
/// </summary>
public sealed class VerificaCompletezzaTool(
    IAgenticContextProvider contextProvider,
    ILogger<VerificaCompletezzaTool> logger,
    IDefinizioneContextProvider? definizioneContext = null,
    IPraticaGenericaStore? praticaStore = null) : IAgentTool
{
    /// <summary>Nome del tool, deve corrispondere a <see cref="GetDefinition"/>.Name.</summary>
    public const string Name = "verifica_completezza";

    private static readonly PassoCompletezza Passo = new();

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
    public bool IsEnabled() => definizioneContext is not null && praticaStore is not null;

    /// <inheritdoc />
    public AiFunctionTool GetDefinition() => new()
    {
        Name = Name,
        Description = "Verifica se la pratica ha tutti i documenti obbligatori per la sua variante. Se manca qualcosa, restituisce anche il testo pronto per la richiesta di integrazione.",
        ParametersJson = ParametersJson,
        Strict = false,
    };

    /// <inheritdoc />
    public async Task<ToolDispatchResult> ExecuteAsync(AiToolCall toolCall, CancellationToken ct = default)
    {
        if (definizioneContext is null || praticaStore is null)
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
            var esito = Passo.Esegui(pratica, definizione);

            return new ToolDispatchResult(
                toolCall.CallId,
                Serialize(new
                {
                    tenant_id = tenantId,
                    completa = esito.Completa,
                    mancanti = esito.Mancanti,
                    richiesta_integrazione_testo = esito.RichiestaIntegrazioneTesto,
                    // Blocco 1a (ordine-lavoro-demo-vendibile.md, 2 settembre 2026): la checklist intera,
                    // non solo i mancanti — Banca Esempio ha chiesto letteralmente di "vedere quali ci sono".
                    richiesti = esito.Richiesti,
                    presenti = esito.Presenti,
                    inattesi = esito.Inattesi,
                }),
                new ToolCallLogEntry("istruttoria", args.PraticaId, ToolCallValidationStatus.Allowed, null, esito.Mancanti.Count, esito.Mancanti.Count, null, null, ToolName: Name),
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
        new ToolCallLogEntry("istruttoria", "", ToolCallValidationStatus.Blocked, message, null, null, null, message, ToolName: Name));

    private static string Serialize(object obj) => JsonSerializer.Serialize(obj, JsonOut);
}
