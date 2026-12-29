using System.Text.Json;
using GECO.Omni.Abstractions;
using GECO.Omni.Cqs.Core.Validazione;
using GECO.Omni.Memory;

namespace GECO.Omni.Cqs.Core;

/// <summary>
/// Estrazione a campi per documenti-immagine (foto/scansioni — R4, gap G1, §4.2 del piano di
/// readiness): stesso contratto <see cref="IDocumentExtractor"/> e stesso schema per tipo
/// (<see cref="DocumentExtractionSchemas"/>) di <see cref="SchemaGuidedDocumentExtractor"/>, ma
/// l'immagine va al modello come <see cref="AiContentPart"/> invece che come testo pre-parsato —
/// nessun <see cref="IDocumentParser"/> coinvolto, l'immagine è il contenuto. Chiama
/// <see cref="IAiResponsesClient.CreateResponseAsync"/> direttamente (non <c>OneShotAsync&lt;T&gt;</c>,
/// che non esiste in una forma che accetti contenuto immagine) e deserializza la risposta a mano,
/// nello stesso formato JSON di <see cref="EstrazioneCampiResponse"/>.
///
/// Stessa confidence composita di <see cref="SchemaGuidedDocumentExtractor"/> via
/// <see cref="ConfidenzaComposita"/>: un campo che fallisce <see cref="FieldFormatValidator"/> è a
/// bassa confidence indipendentemente dal canale con cui è stato letto. Stesso fallimento rumoroso
/// (G5): un'immagine vuota o una risposta senza campi lanciano <see cref="DocumentoIlleggibileException"/>.
///
/// <b>Scope deciso</b>: nessun preprocessing immagine (deskew/denoise, §4.4 — «solo se si sceglie
/// Tesseract locale») e nessun OCR locale come fallback per il perimetro sovrano (§4.2, decisione
/// presa: multimodale gestito ora, Tesseract dopo, non bloccante per L1) — entrambi fuori perimetro
/// di questa sessione.
/// </summary>
public sealed class VisionDocumentExtractor(
    IAiResponsesClient aiClient,
    ExtractionOptions? options = null) : IDocumentExtractor
{
    private const string Istruzioni =
        "Sei un motore di estrazione documentale per pratiche di Cessione del Quinto (CQS). Ti " +
        "viene mostrata la foto o scansione di un documento reale, non testo pulito: può essere " +
        "storta, rumorosa, compressa. Rispondi SOLO con un oggetto JSON valido conforme al formato " +
        "richiesto, senza markdown e senza commenti. Non inventare mai un valore che non riesci a " +
        "leggere nell'immagine: se un campo non è leggibile o assente, restituisci valore null e " +
        "confidence 0.";

    private static readonly JsonSerializerOptions JsonInOpts = new() { PropertyNameCaseInsensitive = true };

    private readonly ExtractionOptions _options = options ?? new ExtractionOptions();

    /// <inheritdoc/>
    public async Task<IReadOnlyList<CampoEstratto>> EstraiCampiAsync(
        Stream contenuto, TipoDocumento tipo, string documentoFonteId, string? nomeFile = null, CancellationToken ct = default)
    {
        using var buffer = new MemoryStream();
        await contenuto.CopyToAsync(buffer, ct);
        var bytes = buffer.ToArray();

        // G5: un'immagine vuota/non caricata è illeggibile per definizione — non ha senso nemmeno
        // interrogare il modello.
        if (bytes.Length == 0)
            throw new DocumentoIlleggibileException(documentoFonteId, "l'immagine è vuota o non è stata caricata correttamente.");

        // R4 punto 2, §4.4: «non si insegue l'accuratezza sulle foto pessime, si progetta attorno al
        // confine» — un'immagine sotto soglia di qualità (sfocatura/risoluzione/skew) viene rifiutata
        // PRIMA di interrogare il modello, non estratta silenziosamente male. Soglie calibrate sul
        // corpus reale D3/D4, vedi QualitaImmagineTests.
        var qualita = QualitaImmagine.Valuta(bytes, _options.QualitaImmagine);
        if (!qualita.Sufficiente)
        {
            throw new DocumentoIlleggibileException(
                documentoFonteId,
                $"qualità insufficiente, ricaricare una scansione/foto più nitida ({qualita.Motivo}).");
        }

        var opts = new AiRequestOptions
        {
            Model = _options.Model,
            Instructions = Istruzioni,
            Temperature = 0f,
            Messages = [AiMessage.UserWithBase64Image(CostruisciPrompt(tipo), Convert.ToBase64String(bytes), MediaTypeDa(nomeFile))],
            ResponseFormat = AiResponseFormat.JsonObject(),
        };

        var risposta = await aiClient.CreateResponseAsync(opts, ct);
        var parsed = JsonSerializer.Deserialize<EstrazioneCampiResponse>(risposta.Text ?? "{}", JsonInOpts);

        // Come nel percorso testo: un array di campi vuoto viola il contratto del prompt ed è un
        // segnale di estrazione fallita (immagine illeggibile), non "nessun dato".
        if (parsed?.Campi is null || parsed.Campi.Count == 0)
            throw new DocumentoIlleggibileException(documentoFonteId, "il modello non ha restituito alcun campo: l'immagine potrebbe essere illeggibile.");

        var grezzi = parsed.Campi
            .Select(c => new CampoEstratto(
                Nome: c.Nome,
                Valore: c.Valore,
                Confidence: Math.Clamp(c.Confidence, 0d, 1d),
                DocumentoFonteId: documentoFonteId,
                Nota: c.Nota))
            .ToList();

        return ConfidenzaComposita.Applica(tipo, grezzi, _options);
    }

    private static string MediaTypeDa(string? nomeFile) => Path.GetExtension(nomeFile ?? "").ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".webp" => "image/webp",
        _ => "image/jpeg",
    };

    private static string CostruisciPrompt(TipoDocumento tipo) =>
        $"""
        Guarda l'immagine allegata (foto o scansione di un documento reale) ed estrai i campi
        elencati nello schema. Per ogni campo dello schema restituisci un oggetto con "nome" (uguale
        a quello nello schema), "valore" (stringa, null se non leggibile), "confidence" (0.0-1.0) e
        "nota" (opzionale, es. perché non leggibile). Restituisci un oggetto JSON con una singola
        proprietà "campi": array di questi oggetti.

        Schema campi attesi:
        {DocumentExtractionSchemas.ToPromptJson(tipo)}
        """;
}
