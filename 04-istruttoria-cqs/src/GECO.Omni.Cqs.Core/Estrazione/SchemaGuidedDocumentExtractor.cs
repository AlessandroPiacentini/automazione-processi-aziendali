using GECO.Omni.Abstractions;
using GECO.Omni.Cqs.Core.Validazione;
using GECO.Omni.Memory;

namespace GECO.Omni.Cqs.Core;

/// <summary>
/// Risposta strutturata attesa dall'LLM: un campo per ogni voce dello schema richiesto, con
/// confidence e nota opzionale. Nome interno: la provenienza (<see cref="CampoEstratto.DocumentoFonteId"/>)
/// non viene mai chiesta al modello, è sempre assegnata dal chiamante.
/// </summary>
internal sealed record CampoEstrattoLlm(string Nome, string? Valore, double Confidence, string? Nota);

/// <summary>Involucro dell'array di campi nella risposta JSON dell'LLM.</summary>
internal sealed record EstrazioneCampiResponse(List<CampoEstrattoLlm>? Campi);

/// <summary>
/// Estrazione a campi schema-guided (FASE 3 del piano): (a) parsing del documento con un
/// <see cref="IDocumentParser"/> esistente (riuso, es. <c>Memory.Documents.Parsers</c>), (b) chiamata
/// LLM strutturata vincolata allo schema del tipo documento, (c) mappatura a
/// <see cref="CampoEstratto"/> con provenienza sempre valorizzata e confidence gating (FASE 3.4).
/// Nessuna estrazione template-based per le «ancore» (INPS/NoiPA/SECCI) in questa fase: il piano la
/// segnala come possibile ottimizzazione, non come requisito (§3.2 — «possono usare»).
///
/// <b>Confidence composita (R3, §4.3)</b>: la confidence auto-dichiarata dall'LLM da sola non è
/// affidabile — è tenuta come segnale, ma un campo che fallisce <see cref="FieldFormatValidator"/>
/// (checksum CF/IBAN, data implausibile, importo fuori range, coerenza anagrafica CF↔nascita/sesso)
/// ha la confidence forzata sotto <see cref="ExtractionOptions.ConfidenzaMassimaFormatoNonValido"/>
/// a prescindere da quanto l'LLM si dichiari sicuro. Il gating HIL (<see cref="ExtractionOptions.MinFieldConfidence"/>)
/// agisce sempre su questa confidence composita, mai sul numero grezzo — logica condivisa con
/// <see cref="VisionDocumentExtractor"/> via <see cref="ConfidenzaComposita"/> (R4), un solo posto
/// dove i due canali (testo/immagine) possono disallinearsi. Il terzo segnale, l'accordo
/// cross-documento (<see cref="CrossDocumentReconciler"/>, R3 punto 3), **non** è applicato qui:
/// richiede la vista sull'intera pratica, non disponibile a un estrattore che opera su un singolo
/// documento alla volta. È applicato dal chiamante — <c>EstraiDocumentoTool</c> (Cqs.Tools), che ha
/// accesso alla pratica intera tramite <c>IPraticaStore</c> — subito dopo questa chiamata, non qui.
///
/// <b>Fallimenti rumorosi (R4, gap G5, §4.4)</b>: testo vuoto dopo il parsing o un array di campi
/// completamente vuoto dal modello lanciano <see cref="DocumentoIlleggibileException"/> invece di
/// restituire silenziosamente campi null come se fosse un esito normale.
/// </summary>
public sealed class SchemaGuidedDocumentExtractor(
    IDocumentParser documentParser,
    IAiResponsesClient aiClient,
    ExtractionOptions? options = null) : IDocumentExtractor
{
    private const string Istruzioni =
        "Sei un motore di estrazione documentale per pratiche di Cessione del Quinto (CQS). " +
        "Rispondi SOLO con un oggetto JSON valido conforme al formato richiesto, senza markdown e " +
        "senza commenti. Non inventare mai un valore assente dal testo: se un campo non è presente, " +
        "restituisci valore null e confidence 0.";

    private readonly ExtractionOptions _options = options ?? new ExtractionOptions();

    /// <inheritdoc/>
    public async Task<IReadOnlyList<CampoEstratto>> EstraiCampiAsync(
        Stream contenuto, TipoDocumento tipo, string documentoFonteId, string? nomeFile = null, CancellationToken ct = default)
    {
        // sourceUri va passato SEMPRE: senza, CompositeDocumentParser non può indovinare il MIME e
        // ripiega sul primo parser registrato.
        var parsed = await documentParser.ParseAsync(contenuto, sourceUri: nomeFile, ct: ct);

        // G5, §4.4: testo vuoto dopo il parsing (es. una scansione senza OCR) è un errore esplicito,
        // non un "nessun campo trovato" silenzioso — non si arriva nemmeno a chiamare l'LLM.
        if (string.IsNullOrWhiteSpace(parsed.FullText))
            throw new DocumentoIlleggibileException(
                documentoFonteId,
                "il testo estratto dal documento è vuoto (es. una scansione senza OCR): serve OCR o un nuovo caricamento del file.");

        var prompt = CostruisciPrompt(parsed.FullText, tipo);

        var risposta = await aiClient.OneShotAsync<EstrazioneCampiResponse>(
            prompt,
            model: _options.Model,
            instructions: Istruzioni,
            temperature: 0f,
            ct: ct);

        // Anche con testo non vuoto, un array di campi completamente vuoto viola il contratto del
        // prompt (un oggetto per ogni voce dello schema, anche se null) — è un segnale di estrazione
        // fallita, non "nessun dato", e va segnalato allo stesso modo.
        if (risposta.Campi is null || risposta.Campi.Count == 0)
            throw new DocumentoIlleggibileException(documentoFonteId, "il modello non ha restituito alcun campo per lo schema atteso.");

        var grezzi = risposta.Campi
            .Select(c => new CampoEstratto(
                Nome: c.Nome,
                Valore: c.Valore,
                Confidence: Math.Clamp(c.Confidence, 0d, 1d),
                DocumentoFonteId: documentoFonteId,
                Nota: c.Nota))
            .ToList();

        return ConfidenzaComposita.Applica(tipo, grezzi, _options);
    }

    private static string CostruisciPrompt(string testoDocumento, TipoDocumento tipo) =>
        $"""
        Estrai dal testo del documento seguente i campi elencati nello schema. Per ogni campo dello
        schema restituisci un oggetto con "nome" (uguale a quello nello schema), "valore" (stringa,
        null se non trovato), "confidence" (0.0-1.0) e "nota" (opzionale). Restituisci un oggetto
        JSON con una singola proprietà "campi": array di questi oggetti.

        Schema campi attesi:
        {DocumentExtractionSchemas.ToPromptJson(tipo)}

        Testo del documento:
        {testoDocumento}
        """;
}
