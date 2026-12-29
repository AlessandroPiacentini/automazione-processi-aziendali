using System.Text.Json;
using System.Text.Json.Serialization;
using GECO.Omni.Abstractions;
using Microsoft.Extensions.Logging;

namespace GECO.Omni.Istruttoria.Tools;

/// <summary>Argomenti dell'LLM per <see cref="EstraiDocumentoTool"/>. Nessuna proprietà per la definizione o il tenant: arrivano sempre dal contesto server-side.</summary>
internal sealed record EstraiDocumentoArgs
{
    [JsonPropertyName("pratica_id")] public string? PraticaId { get; init; }
    [JsonPropertyName("documento_id")] public string? DocumentoId { get; init; }
}

/// <summary>
/// Tool <c>estrai_documento</c>: estrae i campi di un documento della pratica corrente secondo lo
/// schema della definizione attiva e aggiorna la pratica salvata. Equivalente generico di
/// <c>EstraiDocumentoTool</c> (Cqs.Tools) — a differenza del cablato, qui **non** fa anche il
/// riscontro cross-documento: quello è compito di <see cref="ValutaConfrontiTool"/>, una separazione
/// più netta abilitata dal fatto che la spec elenca i due come tool distinti (Fase 4). **F2.3 (22/09):**
/// guscio sottile — parsing argomenti → <see cref="PassoEstrazione"/> → serializzazione.
/// </summary>
/// <remarks>
/// Non dipende da <see cref="IDefinizioneContextProvider"/>: delega interamente a
/// <see cref="IDefinizioneDocumentExtractor"/>, che l'host costruisce già legato alla definizione
/// attiva (composition root, spec §2.3) — questo tool non ha bisogno della <c>DefinizioneFascicolo</c>
/// grezza, solo del suo comportamento.
/// </remarks>
public sealed class EstraiDocumentoTool(
    IAgenticContextProvider contextProvider,
    ILogger<EstraiDocumentoTool> logger,
    IPraticaGenericaStore? praticaStore = null,
    IDefinizioneDocumentExtractor? documentExtractor = null) : IAgentTool
{
    /// <summary>Nome del tool, deve corrispondere a <see cref="GetDefinition"/>.Name.</summary>
    public const string Name = "estrai_documento";

    /// <inheritdoc />
    public string ToolName => Name;

    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };
    private static readonly JsonSerializerOptions JsonOut = new() { WriteIndented = false };

    private const string ParametersJson = """
        {
          "type": "object",
          "properties": {
            "pratica_id": { "type": "string", "description": "Identificativo della pratica in istruttoria." },
            "documento_id": { "type": "string", "description": "Id del documento (nella pratica) da estrarre." }
          },
          "required": ["pratica_id", "documento_id"],
          "additionalProperties": false
        }
        """;

    /// <inheritdoc />
    public bool IsEnabled() => praticaStore is not null && documentExtractor is not null;

    /// <inheritdoc />
    public AiFunctionTool GetDefinition() => new()
    {
        Name = Name,
        Description = "Estrae i campi di un documento della pratica secondo lo schema della definizione attiva, con provenienza e confidenza. Aggiorna la pratica salvata.",
        ParametersJson = ParametersJson,
        Strict = false,
    };

    /// <inheritdoc />
    public async Task<ToolDispatchResult> ExecuteAsync(AiToolCall toolCall, CancellationToken ct = default)
    {
        if (praticaStore is null || documentExtractor is null)
            return ErrorResult(toolCall.CallId, "L'estrazione documentale non è configurata su questo host.");

        EstraiDocumentoArgs args;
        try
        {
            args = JsonSerializer.Deserialize<EstraiDocumentoArgs>(toolCall.ArgumentsJson, JsonOpts)
                ?? throw new InvalidOperationException("Deserializzazione ha restituito null.");
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "estrai_documento: argomenti non deserializzabili: {Args}", toolCall.ArgumentsJson);
            return ErrorResult(toolCall.CallId, $"Argomenti non validi: {ex.Message}");
        }

        if (string.IsNullOrWhiteSpace(args.PraticaId) || string.IsNullOrWhiteSpace(args.DocumentoId))
            return ErrorResult(toolCall.CallId, "I parametri 'pratica_id' e 'documento_id' sono obbligatori.");

        var userCtx = await contextProvider.GetUserContextAsync();
        var tenantId = userCtx?.TenantId;
        if (string.IsNullOrWhiteSpace(tenantId))
            return ErrorResult(toolCall.CallId, "Nessun contesto tenant disponibile per questa richiesta.");

        try
        {
            var pratica = await praticaStore.GetAsync(tenantId, args.PraticaId, ct);
            if (pratica is null)
                return ErrorResult(toolCall.CallId, $"Pratica '{args.PraticaId}' non trovata.");

            var documento = pratica.Documenti.FirstOrDefault(d => d.Id == args.DocumentoId);
            if (documento is null)
                return ErrorResult(toolCall.CallId, $"Documento '{args.DocumentoId}' non presente nella pratica.");

            var contenuto = await praticaStore.GetDocumentContentAsync(tenantId, args.PraticaId, args.DocumentoId, ct);
            if (contenuto is null)
                return ErrorResult(toolCall.CallId, $"Contenuto del documento '{args.DocumentoId}' non trovato.");

            IReadOnlyList<CampoEstrattoGenerico> campi;
            await using (contenuto)
            {
                campi = await new PassoEstrazione(documentExtractor).EseguiAsync(contenuto, documento.TipoDocumentoId, documento.NomeFile, ct);
            }

            await praticaStore.UpdateAsync(tenantId, args.PraticaId, p => p with
            {
                Documenti = p.Documenti.Select(d => d.Id == args.DocumentoId ? d with { Campi = campi } : d).ToList(),
            }, ct);

            var daVerificare = campi.Where(c => c.Nota is not null).ToList();

            return new ToolDispatchResult(
                toolCall.CallId,
                Serialize(new
                {
                    tenant_id = tenantId,
                    documento_id = args.DocumentoId,
                    campi = campi.Select(c => new
                    {
                        c.Nome,
                        c.Valore,
                        c.Confidence,
                        c.Nota,
                        // F2.2 (22/09): stato tipizzato accanto alla Nota testuale — il consumatore
                        // (LiveTranslatorGenerico, App.IstruttoriaDemoWeb) instrada su questi due campi,
                        // non più sul prefisso della Nota. Stato come stringa (nome dell'enum), mai il
                        // valore numerico: un consumatore non deve conoscere l'ordine dei membri.
                        Stato = c.Stato.ToString(),
                        c.GravitaValidatore,
                        riquadro = c.Provenienza.Riquadro is null ? null : new
                        {
                            pagina = c.Provenienza.Riquadro.Pagina,
                            x = c.Provenienza.Riquadro.X,
                            y = c.Provenienza.Riquadro.Y,
                            w = c.Provenienza.Riquadro.W,
                            h = c.Provenienza.Riquadro.H,
                        },
                    }),
                }),
                new ToolCallLogEntry("istruttoria", args.PraticaId, ToolCallValidationStatus.Allowed, null, campi.Count, campi.Count, null, null, ToolName: Name),
                RequestsSuspension: daVerificare.Count > 0);
        }
        catch (DocumentoIstruttoriaIlleggibileException ex)
        {
            logger.LogWarning(ex, "estrai_documento: documento illeggibile '{DocumentoId}'.", args.DocumentoId);
            return ErrorResult(toolCall.CallId, ex.Message, illeggibile: true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "estrai_documento fallito per il tenant '{TenantId}'.", tenantId);
            return ErrorResult(toolCall.CallId, ex.Message);
        }
    }

    /// <param name="callId">Id della chiamata a cui questo risultato risponde.</param>
    /// <param name="message">Il messaggio d'errore, testo libero.</param>
    /// <param name="illeggibile">
    /// F2.2 (22/09): <c>true</c> solo quando il fallimento è un <see cref="DocumentoIstruttoriaIlleggibileException"/>
    /// (documento senza testo/campi utilizzabili) — il consumatore (`LiveTranslatorGenerico`) instrada su
    /// questo campo tipizzato, non più cercando "illeggibile"/"vuoto" nel testo di <paramref name="message"/>.
    /// </param>
    private static ToolDispatchResult ErrorResult(string callId, string message, bool illeggibile = false) => new(
        callId, Serialize(new { error = message, illeggibile }),
        new ToolCallLogEntry("istruttoria", "", ToolCallValidationStatus.Blocked, message, null, null, null, message, ToolName: Name));

    private static string Serialize(object obj) => JsonSerializer.Serialize(obj, JsonOut);
}
