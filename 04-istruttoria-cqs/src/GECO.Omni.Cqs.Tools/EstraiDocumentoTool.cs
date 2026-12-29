using System.Text.Json;
using System.Text.Json.Serialization;
using GECO.Omni.Abstractions;
using GECO.Omni.Cqs;
using Microsoft.Extensions.Logging;

namespace GECO.Omni.Cqs.Tools;

/// <summary>Argomenti dell'LLM per <see cref="EstraiDocumentoTool"/>. Nessuna proprietà TenantId — vedi <see cref="ScreeningAmlArgs"/>.</summary>
internal sealed record EstraiDocumentoArgs
{
    [JsonPropertyName("pratica_id")] public string? PraticaId { get; init; }
    [JsonPropertyName("documento_id")] public string? DocumentoId { get; init; }
}

/// <summary>
/// Tool <c>estrai_documento</c>: estrae i campi di un documento della pratica corrente
/// (schema-guided, con provenienza e confidence — FASE 3) e aggiorna la pratica salvata.
/// Il <c>TenantId</c> viene sempre risolto da <see cref="IAgenticContextProvider"/>.
///
/// <b>Accordo cross-documento (R3, §4.3 punto 3)</b>: dopo aver salvato il documento appena
/// estratto, riconcilia ogni campo condiviso tra i documenti della pratica con
/// <see cref="CrossDocumentReconciler"/> — un importo "plausibile" ma sbagliato (nessun checksum
/// esiste per gli importi, a differenza di CF/IBAN) non viene mai catturato dalla sola validazione
/// di formato: solo il disaccordo con un altro documento della stessa pratica (es. netto in busta
/// paga diverso dal netto in Certificazione Unica) può farlo emergere. Un campo in disaccordo viene
/// marcato "Da verificare" a prescindere da quanto l'estrattore si dichiari sicuro — stesso
/// principio della confidence composita di <c>Cqs.Core.Validazione.ConfidenzaComposita</c>, ma
/// applicato qui (non nell'estrattore, che vede un solo documento alla volta) perché richiede la
/// vista sull'intera pratica, disponibile solo al chiamante.
/// </summary>
public sealed class EstraiDocumentoTool(
    IAgenticContextProvider contextProvider,
    ILogger<EstraiDocumentoTool> logger,
    IPraticaStore? praticaStore = null,
    IDocumentExtractor? documentExtractor = null,
    ICqsAuditTrail? auditTrail = null) : IAgentTool
{
    /// <summary>Nome del tool, deve corrispondere a <see cref="GetDefinition"/>.Name.</summary>
    public const string Name = "estrai_documento";

    /// <summary>
    /// Confidence massima per un campo in disaccordo cross-documento — stesso valore di default di
    /// <c>ExtractionOptions.ConfidenzaMassimaFormatoNonValido</c> (Cqs.Core), non condivisibile da
    /// qui (pacchetto ports-only) ma scelto per coerenza: sempre sotto qualunque soglia HIL ragionevole.
    /// </summary>
    private const double ConfidenzaMassimaDisaccordoCrossDocumento = 0.2;

    /// <summary>
    /// Confidence massima per un campo critico "fonte unica" (R4 punto 2, §4.4) — stesso valore di
    /// <see cref="ConfidenzaMassimaDisaccordoCrossDocumento"/>, nome separato per distinguere in
    /// audit/log il motivo (fonte unica vs. disaccordo) senza cambiarne la scala.
    /// </summary>
    private const double ConfidenzaMassimaFonteUnica = 0.2;

    /// <summary>
    /// Campi critici senza checksum (§4.3/§4.4): <c>CodiceFiscale</c> ha un checksum reale
    /// (<c>FieldFormatValidator</c>, Cqs.Core) e non ne fa parte — per questi quattro, l'unico modo
    /// di corroborare un valore "plausibile ma sbagliato" è il secondo riscontro cross-documento
    /// (<see cref="RiconciliaCrossDocumento"/>); se non esiste (il campo compare in un solo
    /// documento della pratica), non c'è alcun segnale che possa smentirlo — va segnalato come tale,
    /// non lasciato passare silenziosamente. Duplicato apposta rispetto agli elenchi analoghi nei
    /// test harness (nessuna costante condivisa raggiungibile da un pacchetto ports-only).
    /// </summary>
    private static readonly string[] CampiCriticiSenzaChecksum =
        ["NettoMensile", "QuotaCedibile", "QuotaCedibileAttestata", "CessioniODelegheInCorso"];

    /// <summary>
    /// Campi esclusi dal riscontro cross-documento (<see cref="RiconciliaCrossDocumento"/>) perché lo
    /// stesso nome, nello schema di <c>DocumentExtractionSchemas</c> (Cqs.Core), rappresenta grandezze
    /// di periodo diverso in documenti diversi — non lo stesso dato letto due volte, che è l'unica
    /// cosa che <see cref="CrossDocumentReconciler"/> (join per nome esatto) sa confrontare. Trovato
    /// dal vivo generando la demo web (2026-07-24, task "fix falsi disaccordi cross-documento"):
    /// <c>RitenuteIrpef</c>/<c>Addizionali</c> compaiono sia negli schemi MENSILI del pensionato
    /// (<c>ObisM</c>/<c>CedolinoPensione</c>/<c>ComunicazioneCedibilitaInps</c>) sia in
    /// <c>CertificazioneUnica</c> (ANNUA) — un confronto diretto dà uno scostamento enorme
    /// (1200-1650% nei run osservati) e deterministico su OGNI fascicolo pensionato che ha entrambi i
    /// documenti, non un errore di estrazione: è un falso positivo strutturale del join per nome, non
    /// un vero disaccordo. Nessun altro campo condiviso nello schema ricade in questa classe (importi
    /// mensili come <c>NettoMensile</c>/<c>ImportoLordoMensile</c> non compaiono affatto in
    /// <c>CertificazioneUnica</c>, che usa nomi propri — <c>RedditoPensione</c>,
    /// <c>RedditoLavoroDipendenteIndeterminato/Determinato</c>). <b>Non tocca</b> i campi che devono
    /// continuare a essere confrontati: <c>CessioniODelegheInCorso</c> (il caso cross-documento
    /// legittimo — stesso periodo, stessa grandezza, ovunque compaia), <c>QuotaCedibile</c>,
    /// <c>CodiceFiscale</c>, <c>CategoriaPensione</c> (quest'ultima già esclusa naturalmente: è testo,
    /// <see cref="CrossDocumentReconciler"/> scarta i valori non numerici prima di confrontarli).
    /// </summary>
    private static readonly string[] CampiEsclusiRiscontroCrossDocumento = ["RitenuteIrpef", "Addizionali"];

    private const string MarcatoreDaVerificare = "Da verificare";

    private const string MarcatoreFonteUnica = "non verificabile, fonte unica";

    /// <inheritdoc/>
    public string ToolName => Name;

    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };
    private static readonly JsonSerializerOptions JsonOut = new() { WriteIndented = false };

    private const string ParametersJson = """
        {
          "type": "object",
          "properties": {
            "pratica_id": { "type": "string", "description": "Identificativo della pratica in istruttoria." },
            "documento_id": { "type": "string", "description": "Identificativo del documento da estrarre, già caricato nella pratica." }
          },
          "required": ["pratica_id", "documento_id"],
          "additionalProperties": false
        }
        """;

    /// <inheritdoc/>
    public bool IsEnabled() => praticaStore is not null && documentExtractor is not null;

    /// <inheritdoc/>
    public AiFunctionTool GetDefinition() => new()
    {
        Name = Name,
        Description =
            "Estrae i campi da un documento già caricato nella pratica, con provenienza e confidence " +
            "per campo. I campi sotto soglia di confidence vengono marcati per revisione umana.",
        ParametersJson = ParametersJson,
        Strict = false,
    };

    /// <inheritdoc/>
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

            var documento = pratica.Documenti.FirstOrDefault(d => d.Id == args.DocumentoId);
            if (documento is null)
                return ErrorResult(toolCall.CallId, $"Documento '{args.DocumentoId}' non presente nella pratica '{args.PraticaId}'.");

            var contenuto = await praticaStore.GetDocumentContentAsync(tenantId, args.DocumentoId, ct);
            if (contenuto is null)
                return ErrorResult(toolCall.CallId, $"Contenuto del documento '{args.DocumentoId}' non disponibile.");

            var campi = await documentExtractor.EstraiCampiAsync(contenuto, documento.Tipo, args.DocumentoId, documento.NomeFile, ct);

            // Riconciliazione + salvataggio atomici (IPraticaStore.UpdateAsync, non un GetAsync+SaveAsync
            // separato): quando l'orchestratore dispatcha più estrai_documento nello stesso turno
            // (il caso normale), ogni chiamata deve riconciliare contro lo stato PIÙ RECENTE della
            // pratica — comprese le sorelle che hanno già salvato la propria estrazione nel frattempo —
            // non contro l'istantanea letta all'inizio di questo metodo (che può essere ormai stale e
            // far perdere sia aggiornamenti delle sorelle, sia disaccordi cross-documento reali). La
            // chiamata LLM sopra resta fuori dal lock: solo la sezione critica letta-modifica-scritta
            // (rapida, in memoria) è serializzata per pratica.
            var incongruenzeCrossDoc = new List<IncongruenzaCrossDocumento>();
            var nuoviFonteUnica = 0;
            var praticaFinale = await praticaStore.UpdateAsync(tenantId, args.PraticaId, praticaCorrente =>
            {
                var documentoAggiornato = documento with { Campi = campi };
                var praticaConDocumentoAggiornato = praticaCorrente with
                {
                    Documenti = praticaCorrente.Documenti.Select(d => d.Id == args.DocumentoId ? documentoAggiornato : d).ToList(),
                };

                // R3 §4.3 punto 3: terzo segnale della confidence composita, applicato qui perché
                // richiede la vista sull'intera pratica (vedi commento XML della classe).
                var (praticaRiconciliata, incongruenze) = RiconciliaCrossDocumento(praticaConDocumentoAggiornato);
                incongruenzeCrossDoc.AddRange(incongruenze);

                // R4 punto 2, §4.4: un campo critico senza checksum presente in un solo documento della
                // pratica non ha alcun segnale (né formato né cross-documento) che possa smentirlo o
                // confermarlo — va marcato esplicitamente "non verificabile", non lasciato passare.
                var (praticaMarcata, fonteUnica) = MarcaCampiCriticiConFonteUnica(praticaRiconciliata);
                nuoviFonteUnica = fonteUnica;
                return praticaMarcata;
            }, ct) ?? throw new InvalidOperationException($"Pratica '{args.PraticaId}' scomparsa durante l'estrazione.");

            var documentoRiconciliato = praticaFinale.Documenti.Single(d => d.Id == args.DocumentoId);
            var campiRiconciliati = documentoRiconciliato.Campi;

            var notaChiamata = $"CampiEstratti:{campiRiconciliati.Count}"
                + (incongruenzeCrossDoc.Count > 0 ? $"; IncongruenzeCrossDocumento:{incongruenzeCrossDoc.Count}" : "")
                + (nuoviFonteUnica > 0 ? $"; CampiFonteUnica:{nuoviFonteUnica}" : "");
            await CqsAuditBestEffort.ChiamataToolAsync(auditTrail, logger, Name, args.PraticaId, notaChiamata, ct);
            foreach (var campo in campiRiconciliati)
                await CqsAuditBestEffort.EstrazioneAsync(auditTrail, logger, Name, args.PraticaId, documentoRiconciliato, campo, ct);

            // Sospensione condizionata (FASE 10): un campo sotto soglia di confidence — per
            // validazione di formato (R3) o per disaccordo cross-documento (R3 punto 3, sopra) —
            // richiede approvazione umana esplicita prima di proseguire (PuntoHil.CampoBassaConfidence).
            // "Da verificare" duplica il marcatore di SchemaGuidedDocumentExtractor/HilPolicy
            // (Cqs.Core, non raggiungibile da qui — pacchetto ports-only).
            var campoBassaConfidence = campiRiconciliati.Any(c => c.Nota?.Contains(MarcatoreDaVerificare, StringComparison.OrdinalIgnoreCase) == true);

            return new ToolDispatchResult(
                toolCall.CallId,
                Serialize(new
                {
                    tenant_id = tenantId,
                    documento_id = args.DocumentoId,
                    campi = campiRiconciliati.Select(c => new { c.Nome, c.Valore, c.Confidence, c.Nota }),
                }),
                new ToolCallLogEntry(
                    "cqs", args.PraticaId, ToolCallValidationStatus.Allowed, null,
                    campiRiconciliati.Count, campiRiconciliati.Count, null, null, ToolName: Name),
                RequestsSuspension: campoBassaConfidence);
        }
        catch (DocumentoIlleggibileException ex)
        {
            // G5, §4.4 del piano di readiness: un documento illeggibile è un fallimento esplicito,
            // non un errore generico — va in audit come tale (non solo loggato), così l'ispezione
            // di una pratica (CqsAuditTrail.RicostruisciPraticaAsync) lo vede.
            logger.LogWarning(ex, "estrai_documento: documento illeggibile per il tenant '{TenantId}'.", tenantId);
            await CqsAuditBestEffort.ChiamataToolAsync(auditTrail, logger, Name, args.PraticaId, $"Illeggibile: {ex.Message}", ct);
            return ErrorResult(toolCall.CallId, ex.Message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "estrai_documento fallito per il tenant '{TenantId}'.", tenantId);
            return ErrorResult(toolCall.CallId, ex.Message);
        }
    }

    private static ToolDispatchResult ErrorResult(string callId, string message) => new(
        callId, Serialize(new { error = message }),
        new ToolCallLogEntry("cqs", "", ToolCallValidationStatus.Blocked, message, null, null, null, message));

    private static string Serialize(object obj) => JsonSerializer.Serialize(obj, JsonOut);

    /// <summary>
    /// Confronta ogni campo condiviso da almeno due documenti della pratica (<see cref="CrossDocumentReconciler"/>)
    /// e marca "Da verificare" i campi in disaccordo, su entrambi i documenti coinvolti — anche se
    /// il campo ha già superato la validazione di formato (nessun checksum esiste per un importo
    /// "plausibile ma sbagliato": solo il disaccordo con un altro documento può farlo emergere).
    /// Un campo coinvolto in più incongruenze (es. riferimento per più confronti dello stesso nome
    /// campo) viene marcato una sola volta, non una volta per incongruenza.
    /// </summary>
    private static (Pratica Pratica, IReadOnlyList<IncongruenzaCrossDocumento> Incongruenze) RiconciliaCrossDocumento(Pratica pratica)
    {
        var nomiCampo = pratica.Documenti
            .SelectMany(d => d.Campi)
            .Where(c => c.Valore is not null)
            .Select(c => c.Nome)
            .Distinct()
            .Except(CampiEsclusiRiscontroCrossDocumento)
            .ToList();

        var incongruenze = nomiCampo
            .SelectMany(nome => CrossDocumentReconciler.ConfrontaStrutturato(pratica.Documenti, nome))
            .ToList();

        if (incongruenze.Count == 0)
            return (pratica, incongruenze);

        var messaggiPerCampo = new Dictionary<(string DocumentoId, string NomeCampo), List<string>>();
        void Registra(string documentoId, string nomeCampo, string messaggio)
        {
            var chiave = (documentoId, nomeCampo);
            if (!messaggiPerCampo.TryGetValue(chiave, out var lista))
                messaggiPerCampo[chiave] = lista = [];
            lista.Add(messaggio);
        }
        foreach (var i in incongruenze)
        {
            Registra(i.DocumentoIdRiferimento, i.NomeCampo, i.Messaggio);
            Registra(i.DocumentoIdConfronto, i.NomeCampo, i.Messaggio);
        }

        var documentiAggiornati = pratica.Documenti.Select(documento =>
        {
            var campiAggiornati = documento.Campi.Select(campo =>
            {
                if (!messaggiPerCampo.TryGetValue((documento.Id, campo.Nome), out var messaggi))
                    return campo;

                var notaDisaccordo = $"{MarcatoreDaVerificare}: disaccordo cross-documento. {string.Join(" ", messaggi)}";
                var notaCombinata = string.IsNullOrWhiteSpace(campo.Nota) ? notaDisaccordo : $"{campo.Nota} {notaDisaccordo}";

                return campo with
                {
                    Confidence = Math.Min(campo.Confidence, ConfidenzaMassimaDisaccordoCrossDocumento),
                    Nota = notaCombinata,
                };
            }).ToList();

            return documento with { Campi = campiAggiornati };
        }).ToList();

        return (pratica with { Documenti = documentiAggiornati }, incongruenze);
    }

    /// <summary>
    /// Marca "non verificabile: fonte unica" ogni campo critico senza checksum
    /// (<see cref="CampiCriticiSenzaChecksum"/>) che compare con un valore in un solo documento
    /// della pratica — nessun checksum lo può validare (a differenza di CF/IBAN) e nessun secondo
    /// documento lo può corroborare o smentire (a differenza di <see cref="RiconciliaCrossDocumento"/>).
    /// Rigira su ogni chiamata come <see cref="RiconciliaCrossDocumento"/> (economico con i 3-5
    /// documenti tipici di una pratica CQS) e non duplica la nota se il campo è già marcato da una
    /// chiamata precedente. <c>NuoviFonteUnica</c> conta solo i campi marcati per la prima volta in
    /// questa chiamata (per l'audit), non il totale dei campi già marcati nella pratica.
    /// </summary>
    private static (Pratica Pratica, int NuoviFonteUnica) MarcaCampiCriticiConFonteUnica(Pratica pratica)
    {
        var nuovi = 0;

        var documentiAggiornati = pratica.Documenti.Select(documento =>
        {
            var campiAggiornati = documento.Campi.Select(campo =>
            {
                if (campo.Valore is null || !CampiCriticiSenzaChecksum.Contains(campo.Nome))
                    return campo;
                if (campo.Nota?.Contains(MarcatoreFonteUnica, StringComparison.OrdinalIgnoreCase) == true)
                    return campo;

                var numeroFonti = pratica.Documenti.Count(d => d.Campi.Any(c => c.Nome == campo.Nome && c.Valore is not null));
                if (numeroFonti > 1)
                    return campo;

                nuovi++;
                var notaFonteUnica = $"{MarcatoreDaVerificare}: {MarcatoreFonteUnica} (nessun checksum, nessun secondo riscontro cross-documento).";
                var notaCombinata = string.IsNullOrWhiteSpace(campo.Nota) ? notaFonteUnica : $"{campo.Nota} {notaFonteUnica}";

                return campo with
                {
                    Confidence = Math.Min(campo.Confidence, ConfidenzaMassimaFonteUnica),
                    Nota = notaCombinata,
                };
            }).ToList();

            return documento with { Campi = campiAggiornati };
        }).ToList();

        return (pratica with { Documenti = documentiAggiornati }, nuovi);
    }
}
