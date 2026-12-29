using System.Text.Json;
using System.Text.Json.Serialization;
using GECO.Omni.Abstractions;
using GECO.Omni.Judge;
using Microsoft.Extensions.Logging;

namespace GECO.Omni.Istruttoria.Tools;

/// <summary>Argomenti dell'LLM per <see cref="ValutaCoerenzaTool"/>.</summary>
internal sealed record ValutaCoerenzaArgs
{
    [JsonPropertyName("pratica_id")] public string? PraticaId { get; init; }
}

/// <summary>
/// Tool <c>valuta_coerenza</c>: valuta la
/// coerenza documentale della pratica corrente con <see cref="IJudgeService"/> e la rubrica dichiarata
/// in <c>giudice.rubrica</c> — equivalente generico di <c>ValutaCoerenzaTool</c> (Cqs.Tools), ma senza
/// rubrica cablata: ogni definizione porta la propria. Le evidenze sono i campi già estratti di ogni
/// documento della pratica (nome, valore, confidence, nota), esattamente come nel cablato.
/// <b>Nessun ensemble</b> (a differenza di <c>CoerenzaDocumentaleGate</c>, Cqs.Core): l'ensemble a più
/// run è una scelta di robustezza empirica specifica al dominio CQS (misurata su quel giudizio
/// particolare), non un requisito generico della spec — una singola chiamata a
/// <see cref="IJudgeService.JudgeAsync"/> è la forma minima corretta per il motore generico.
/// **Disabilitato per costruzione se <c>giudice.attivo</c> è <c>false</c>** (stesso principio di
/// <see cref="ScreeningAmlTool"/> per <c>aml.attivo</c>). **F2.3 (22/09):** guscio sottile — parsing
/// argomenti → <see cref="PassoCoerenza"/> → serializzazione.
/// </summary>
public sealed class ValutaCoerenzaTool(
    IAgenticContextProvider contextProvider,
    ILogger<ValutaCoerenzaTool> logger,
    IDefinizioneContextProvider? definizioneContext = null,
    IPraticaGenericaStore? praticaStore = null,
    IJudgeService? judgeService = null) : IAgentTool
{
    /// <summary>Nome del tool, deve corrispondere a <see cref="GetDefinition"/>.Name.</summary>
    public const string Name = "valuta_coerenza";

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
    public bool IsEnabled() => definizioneContext is not null && praticaStore is not null && judgeService is not null;

    /// <inheritdoc />
    public AiFunctionTool GetDefinition() => new()
    {
        Name = Name,
        Description = "Valuta la coerenza documentale della pratica corrente con il giudice AI e la rubrica dichiarata dalla definizione attiva. Un'incoerenza blocca la pratica.",
        ParametersJson = ParametersJson,
        Strict = false,
    };

    /// <inheritdoc />
    public async Task<ToolDispatchResult> ExecuteAsync(AiToolCall toolCall, CancellationToken ct = default)
    {
        if (definizioneContext is null || praticaStore is null || judgeService is null)
            return ErrorResult(toolCall.CallId, "La valutazione di coerenza non è configurata su questo host.");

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
            var r = await new PassoCoerenza(judgeService).EseguiAsync(tenantId, pratica, definizione, ct);

            return new ToolDispatchResult(
                toolCall.CallId,
                Serialize(new
                {
                    tenant_id = tenantId,
                    coerente = r.Coerente,
                    incongruenze = r.Incongruenze,
                    motivazioni = r.Motivazioni,
                }),
                new ToolCallLogEntry("istruttoria", args.PraticaId, ToolCallValidationStatus.Allowed, null, r.NumeroRilievi, r.NumeroRilievi, null, null, ToolName: Name),
                // Regola di prodotto (SospensionePipeline, Punto 3, 31 agosto 2026): D1.3 ha tolto al
                // giudice il potere di decidere l'esito (V32 impedisce 'giudice.gravita: bloccante' al
                // caricamento) — questa riga usava ancora '!coerente' grezzo, quindi il giudice manteneva
                // il potere di fermare la PIPELINE anche dopo aver perso quello di fermare l'ESITO: al
                // giudice avevamo tolto il voto e lasciato il freno a mano. Derivata ora dalla gravità
                // reale — sempre false finché V32 tiene (mai bloccante), corretta anche se V32 cambiasse.
                RequestsSuspension: SospensionePipeline.DaGravita(definizione.Giudice.Gravita) && !r.Coerente);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "valuta_coerenza fallito per il tenant '{TenantId}'.", tenantId);
            return ErrorResult(toolCall.CallId, ex.Message);
        }
    }

    private static ToolDispatchResult ErrorResult(string callId, string message) => new(
        callId, Serialize(new { error = message }),
        new ToolCallLogEntry("istruttoria", "", ToolCallValidationStatus.Blocked, message, null, null, null, message, ToolName: Name));

    private static string Serialize(object obj) => JsonSerializer.Serialize(obj, JsonOut);
}
