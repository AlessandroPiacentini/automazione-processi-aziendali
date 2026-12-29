using System.Text.Json;
using System.Text.Json.Serialization;
using GECO.Omni.Abstractions;
using Microsoft.Extensions.Logging;

namespace GECO.Omni.Istruttoria.Tools;

/// <summary>Argomenti dell'LLM per <see cref="EseguiCalcoloTool"/>. Nessuna proprietà per gli input del calcolo: vengono sempre consolidati dai campi già estratti della pratica, mai passati dall'LLM (stesso principio del <c>TenantId</c> — un calcolo di dominio non deve fidarsi di numeri suggeriti dal modello).</summary>
internal sealed record EseguiCalcoloArgs
{
    [JsonPropertyName("pratica_id")] public string? PraticaId { get; init; }
    [JsonPropertyName("calcolo_id")] public string? CalcoloId { get; init; }
}

/// <summary>
/// Tool <c>esegui_calcolo</c>: esegue uno dei <c>calcoli[]</c> della definizione attiva (es. quota
/// cedibile) sui valori consolidati della pratica. Equivalente generico di
/// <c>CalcolaQuotaCedibileTool</c> (Cqs.Tools), ma non specifico alla quota: <c>calcolo_id</c> sceglie
/// quale calcolo dichiarato nella definizione eseguire. **F2.3 (22/09):** guscio sottile — parsing
/// argomenti → <see cref="PassoCalcoli"/> → serializzazione.
/// </summary>
public sealed class EseguiCalcoloTool(
    IAgenticContextProvider contextProvider,
    ILogger<EseguiCalcoloTool> logger,
    IDefinizioneContextProvider? definizioneContext = null,
    IPraticaGenericaStore? praticaStore = null,
    IReadOnlyDictionary<string, ICalcoloDominio>? calcolatori = null) : IAgentTool
{
    /// <summary>Nome del tool, deve corrispondere a <see cref="GetDefinition"/>.Name.</summary>
    public const string Name = "esegui_calcolo";

    private static readonly PassoCalcoli Passo = new();

    /// <inheritdoc />
    public string ToolName => Name;

    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };
    private static readonly JsonSerializerOptions JsonOut = new() { WriteIndented = false };

    private const string ParametersJson = """
        {
          "type": "object",
          "properties": {
            "pratica_id": { "type": "string", "description": "Identificativo della pratica in istruttoria." },
            "calcolo_id": { "type": "string", "description": "Id del calcolo da eseguire, come dichiarato in 'calcoli[].id' della definizione." }
          },
          "required": ["pratica_id", "calcolo_id"],
          "additionalProperties": false
        }
        """;

    /// <inheritdoc />
    public bool IsEnabled() => definizioneContext is not null && praticaStore is not null && calcolatori is not null;

    /// <inheritdoc />
    public AiFunctionTool GetDefinition() => new()
    {
        Name = Name,
        Description = "Esegue un calcolo di dominio dichiarato nella definizione attiva (es. quota cedibile) sui valori già estratti della pratica. Restituisce le uscite e ogni passaggio del calcolo, ispezionabile.",
        ParametersJson = ParametersJson,
        Strict = false,
    };

    /// <inheritdoc />
    public async Task<ToolDispatchResult> ExecuteAsync(AiToolCall toolCall, CancellationToken ct = default)
    {
        if (definizioneContext is null || praticaStore is null || calcolatori is null)
            return ErrorResult(toolCall.CallId, "L'esecuzione di calcoli non è configurata su questo host.");

        EseguiCalcoloArgs args;
        try
        {
            args = JsonSerializer.Deserialize<EseguiCalcoloArgs>(toolCall.ArgumentsJson, JsonOpts)
                ?? throw new InvalidOperationException("Deserializzazione ha restituito null.");
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "esegui_calcolo: argomenti non deserializzabili: {Args}", toolCall.ArgumentsJson);
            return ErrorResult(toolCall.CallId, $"Argomenti non validi: {ex.Message}");
        }

        if (string.IsNullOrWhiteSpace(args.PraticaId) || string.IsNullOrWhiteSpace(args.CalcoloId))
            return ErrorResult(toolCall.CallId, "I parametri 'pratica_id' e 'calcolo_id' sono obbligatori.");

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
            var r = Passo.Esegui(args.CalcoloId, pratica, definizione, calcolatori);
            var risultato = r.Calcolo;

            // Punto 1, passo B: 'calcoli[].mostra_passaggi'
            // era dichiarato e mai letto — i passaggi erano sempre inclusi, a prescindere dal flag. Un
            // istituto può volerli nascondere in certi contesti (segnalato dall'utente, scelta di
            // prodotto reale) — il calcolo runner.Esegui() gira comunque identico, cambia solo cosa esce
            // nel JSON: 'null' quando il flag è spento, mai un array vuoto (che direbbe "nessun
            // passaggio", non "nascosto"). Scelta di presentazione, non di calcolo: resta qui, non nel passo.
            var mostraPassaggi = definizione.Calcoli.First(c => c.Id == args.CalcoloId).MostraPassaggi;

            return new ToolDispatchResult(
                toolCall.CallId,
                Serialize(new
                {
                    tenant_id = tenantId,
                    calcolo_id = args.CalcoloId,
                    uscite = risultato.Uscite,
                    // Blocco 2b (ordine-lavoro-demo-vendibile.md, 2 settembre 2026): l'origine di un
                    // passaggio di INGRESSO (es. 'NettoMensileCertificato' — vedi QuotaCedibileCalcoloDominio)
                    // è il documento che ha fornito il valore vincente per quel nome di campo — riusa
                    // r.ValoriPerCampo, già calcolato dal passo, non lo ricalcola. Un passaggio CALCOLATO
                    // (nessun campo con quel nome nella pratica) non ha origine: 'null' -> il traduttore lo
                    // mostra come "calcolato".
                    passaggi = mostraPassaggi ? risultato.Passaggi.Select(p => new
                    {
                        p.Nome,
                        p.Descrizione,
                        p.Valore,
                        origine = r.ValoriPerCampo.TryGetValue(p.Nome, out var vd) && vd.Count > 0
                            ? vd.Select(v => v.DocumentoId).Distinct().ToList()
                            : null,
                    }) : null,
                    motivo = risultato.Motivo,
                }),
                new ToolCallLogEntry("istruttoria", args.PraticaId, ToolCallValidationStatus.Allowed, null, risultato.Passaggi.Count, risultato.Passaggi.Count, null, null, ToolName: Name));
        }
        catch (InvalidOperationException ex)
        {
            logger.LogWarning(ex, "esegui_calcolo: calcolo '{CalcoloId}' non risolvibile.", args.CalcoloId);
            return ErrorResult(toolCall.CallId, ex.Message);
        }
        catch (NotSupportedException ex)
        {
            logger.LogWarning(ex, "esegui_calcolo: motore non supportato per '{CalcoloId}'.", args.CalcoloId);
            return ErrorResult(toolCall.CallId, ex.Message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "esegui_calcolo fallito per il tenant '{TenantId}'.", tenantId);
            return ErrorResult(toolCall.CallId, ex.Message);
        }
    }

    private static ToolDispatchResult ErrorResult(string callId, string message) => new(
        callId, Serialize(new { error = message }),
        new ToolCallLogEntry("istruttoria", "", ToolCallValidationStatus.Blocked, message, null, null, null, message, ToolName: Name));

    private static string Serialize(object obj) => JsonSerializer.Serialize(obj, JsonOut);
}
