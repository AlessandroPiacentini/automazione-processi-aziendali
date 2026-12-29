using System.Text.Json;
using System.Text.Json.Serialization;
using GECO.Omni.Abstractions;
using Microsoft.Extensions.Logging;

namespace GECO.Omni.Istruttoria.Tools;

/// <summary>Argomenti dell'LLM per <see cref="ValutaConfrontiTool"/>.</summary>
internal sealed record ValutaConfrontiArgs
{
    [JsonPropertyName("pratica_id")] public string? PraticaId { get; init; }
}

/// <summary>
/// Tool <c>valuta_confronti</c>: esegue tutti i <c>confronti[]</c> della definizione attiva sulla
/// pratica corrente — i 4 tipi (tolleranza/uguaglianza/espressione/presenza), il filtro per
/// <c>periodo</c> (spec §3.3) e la marcatura "campo critico senza corroborazione" (spec §4.4).
/// Sostituisce, in forma generica, sia <c>CrossDocumentReconciler</c> sia la marcatura fonte-unica che
/// nel cablato vivevano dentro <c>EstraiDocumentoTool</c> — qui sono un passaggio esplicito e
/// separato, eseguibile in qualunque momento sull'intera pratica accumulata. **F2.3 (22/09):** guscio
/// sottile — parsing argomenti → <see cref="PassoConfronti"/> → serializzazione.
/// </summary>
public sealed class ValutaConfrontiTool(
    IAgenticContextProvider contextProvider,
    ILogger<ValutaConfrontiTool> logger,
    IDefinizioneContextProvider? definizioneContext = null,
    IPraticaGenericaStore? praticaStore = null) : IAgentTool
{
    /// <summary>Nome del tool, deve corrispondere a <see cref="GetDefinition"/>.Name.</summary>
    public const string Name = "valuta_confronti";

    private static readonly PassoConfronti Passo = new();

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
        Description = "Esegue tutti i confronti (cross-documento e non) della definizione attiva sulla pratica corrente: tolleranza, uguaglianza, espressione, presenza. Segnala i campi critici presenti in un solo documento.",
        ParametersJson = ParametersJson,
        Strict = false,
    };

    /// <inheritdoc />
    public async Task<ToolDispatchResult> ExecuteAsync(AiToolCall toolCall, CancellationToken ct = default)
    {
        if (definizioneContext is null || praticaStore is null)
            return ErrorResult(toolCall.CallId, "La valutazione dei confronti non è configurata su questo host.");

        ValutaConfrontiArgs args;
        try
        {
            args = JsonSerializer.Deserialize<ValutaConfrontiArgs>(toolCall.ArgumentsJson, JsonOpts)
                ?? throw new InvalidOperationException("Deserializzazione ha restituito null.");
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "valuta_confronti: argomenti non deserializzabili: {Args}", toolCall.ArgumentsJson);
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
            var policyCliente = await definizioneContext.GetPolicyClienteAsync(ct);
            var r = Passo.Esegui(pratica, definizione, policyCliente);

            return new ToolDispatchResult(
                toolCall.CallId,
                Serialize(new
                {
                    tenant_id = tenantId,
                    esiti = r.Esiti.Select(e => new { e.ConfrontoId, e.Nome, e.Esito, e.Gravita, e.Dettaglio, e.Famiglia }),
                    campo_critico_senza_corroborazione = r.CampoCriticoSenzaCorroborazione,
                    // Diagnosi P0: il booleano da solo non dice a
                    // chi si riferisce — un campo critico "fonte unica" può essere un campo del tutto
                    // diverso da quello che l'utente sta osservando nel fascicolo.
                    campi_fonte_unica = r.CampiFonteUnica,
                    disaccordo_critico = r.DisaccordiBloccanti.Count > 0,
                    disaccordi_bloccanti = r.DisaccordiBloccanti.Select(DescriviDisaccordo),
                    disaccordi_informativi = r.DisaccordiInformativi.Select(DescriviDisaccordo),
                    campi_obbligatori_mancanti = r.CampiObbligatoriMancanti.Select(m => new
                    {
                        campo = m.Campo,
                        documento = m.DocumentoId,
                        gravita = m.Gravita,
                        dettaglio = $"Campo obbligatorio '{m.Campo}' non presente nel documento '{m.DocumentoId}'.",
                    }),
                }),
                new ToolCallLogEntry("istruttoria", args.PraticaId, ToolCallValidationStatus.Allowed, null, r.Esiti.Count, r.Esiti.Count, null, null, ToolName: Name),
                // Regola di prodotto (SospensionePipeline, Punto 3, 31 agosto 2026): SOLO un esito
                // bloccante — o il suo equivalente dichiarato (disaccordoCritico, Punto 0) — autorizza la
                // sospensione. 'fonteUnica' NON autorizza più: D1.3 l'ha declassata a informazione (mai un
                // difetto), fermare la pipeline per un'informazione era la stessa incoerenza corretta
                // sopra per il giudice — trovato rigirando il gate dal vivo (Strato 3, "la race del
                // dispatch parallelo"), 'fonte unica' è comune e innescava il troncamento dei fratelli di
                // batch molto più spesso di quanto la pratica avesse un problema reale.
                RequestsSuspension: r.Bloccante);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "valuta_confronti fallito per il tenant '{TenantId}'.", tenantId);
            return ErrorResult(toolCall.CallId, ex.Message);
        }
    }

    private static object DescriviDisaccordo(ConsolidamentoPratica.DisaccordoCampo d) => new
    {
        campo = d.Campo,
        dettaglio = $"Campo '{d.Campo}' non è uguale su tutti i documenti: " +
            string.Join(", ", d.Valori.Select(v => $"{v.DocumentoId}='{v.Valore}'")) + ".",
        valori = d.Valori.Select(v => new { documento = v.DocumentoId, valore = v.Valore }),
    };

    private static ToolDispatchResult ErrorResult(string callId, string message) => new(
        callId, Serialize(new { error = message }),
        new ToolCallLogEntry("istruttoria", "", ToolCallValidationStatus.Blocked, message, null, null, null, message, ToolName: Name));

    private static string Serialize(object obj) => JsonSerializer.Serialize(obj, JsonOut);
}
