using System.Text.Json;
using GECO.Omni.Abstractions;
using GECO.Omni.Istruttoria.Core.Validazione;

namespace GECO.Omni.Istruttoria.Core.Motori;

/// <summary>
/// Estrazione a campi guidata dalla definizione attiva per documenti-immagine (foto/scansioni) —
/// equivalente generico di <c>VisionDocumentExtractor</c> (Cqs.Core), D3 dell'ordine di lavoro Demo 1
///: stesso contratto <see cref="IDefinizioneDocumentExtractor"/>
/// e stesso schema per documento (<see cref="IDefinizioneSchemaProvider.CampiPer"/>) di
/// <see cref="SchemaGuidedDefinizioneExtractor"/>, ma l'immagine va al modello come contenuto
/// (<see cref="AiMessage.UserWithBase64Image"/>) invece che come testo pre-parsato — nessun
/// <c>IDocumentParser</c> coinvolto. Chiama <see cref="IAiResponsesClient.CreateResponseAsync"/>
/// direttamente (<c>OneShotAsync&lt;T&gt;</c> non ha una forma che accetti contenuto immagine) e
/// deserializza la risposta a mano, nello stesso formato JSON di <see cref="EstrazioneCampiResponse"/>
/// (riusato perché <c>internal</c> nello stesso assembly di <see cref="SchemaGuidedDefinizioneExtractor"/>).
///
/// <b>Stessa confidence composita del percorso testo</b>: un campo coperto da <c>validatori[]</c> la cui
/// validazione formale fallisce ha la confidence forzata sotto soglia, a prescindere da quanto l'LLM si
/// dichiari sicuro — nessuna riparazione deterministica del codice fiscale spaziato qui (a differenza
/// di <see cref="SchemaGuidedDefinizioneExtractor"/>): quella tecnica cerca un candidato nel testo
/// grezzo del documento, che qui non esiste (l'immagine non passa da <c>IDocumentParser</c>) — stessa
/// scelta del cablato <c>VisionDocumentExtractor</c>, che non la fa nemmeno lui.
///
/// <b>Nessun riquadro</b> (<c>Provenienza.Riquadro</c> sempre <c>null</c>): <c>IRiquadroLocator</c>
/// legge il text layer di un PDF e su un'immagine non ha nulla da localizzare — non simulato (D4 del
/// contratto <c>IRiquadroLocator</c>, spec §6.2 dell'ordine di lavoro).
///
/// <b>Guardrail qualità immagine</b> (§6.3): <see cref="QualitaImmagine.Valuta"/> gira PRIMA di
/// interrogare il modello — un'immagine sotto soglia è rifiutata esplicitamente, mai estratta
/// silenziosamente male.
/// </summary>
public sealed class VisionDefinizioneExtractor(
    DefinizioneFascicolo definizione,
    IAiResponsesClient aiClient,
    string? modello = null,
    long? seed = null,
    QualitaImmagineOptions? qualitaImmagine = null) : IDefinizioneDocumentExtractor
{
    /// <summary>Stesso valore di default di <c>SchemaGuidedDefinizioneExtractor.ConfidenzaMassimaFormatoNonValido</c>, per coerenza fra i due percorsi.</summary>
    public const double ConfidenzaMassimaFormatoNonValido = 0.2;

    private const string Istruzioni =
        "Sei un motore di estrazione documentale per pratiche di istruttoria. Ti viene mostrata la " +
        "foto o scansione di un documento reale: può essere storto, sfocato, scritto a mano, con " +
        "correzioni sopra il testo. Rispondi SOLO con un oggetto JSON valido conforme al formato " +
        "richiesto, senza markdown e senza commenti. Non inventare mai un valore che non riesci a " +
        "leggere con certezza: se un campo non è leggibile o assente restituisci valore null, " +
        "confidence 0 e una nota che dice cosa non si legge. Non convertire, non arrotondare e non " +
        "completare un valore parziale. Se la descrizione di un campo contiene un esempio fra " +
        "virgolette, è solo per spiegarti il formato atteso: non è mai un valore da restituire, " +
        "nemmeno se l'immagine non c'entra nulla con il documento atteso o non trovi nulla di " +
        "meglio — in quel caso il campo resta null.";

    private static readonly JsonSerializerOptions JsonInOpts = new() { PropertyNameCaseInsensitive = true };

    private readonly IDefinizioneSchemaProvider _schema = new DefinizioneSchemaProvider(definizione);
    private readonly QualitaImmagineOptions _qualitaImmagine = qualitaImmagine ?? new QualitaImmagineOptions();

    /// <inheritdoc />
    public async Task<IReadOnlyList<CampoEstrattoGenerico>> EstraiCampiAsync(
        Stream contenuto, string documentoId, string nomeFile, CancellationToken ct = default)
    {
        var campiSchema = _schema.CampiPer(documentoId);
        if (campiSchema.Count == 0)
            throw new InvalidOperationException($"Nessuno schema campi definito per il documento '{documentoId}' in '{definizione.Id}'.");

        byte[] bytes;
        using (var buffer = new MemoryStream())
        {
            await contenuto.CopyToAsync(buffer, ct);
            bytes = buffer.ToArray();
        }

        // Un'immagine vuota/non caricata è illeggibile per definizione — non ha senso nemmeno
        // interrogare il modello.
        if (bytes.Length == 0)
            throw new DocumentoIstruttoriaIlleggibileException($"L'immagine del documento '{documentoId}' è vuota o non è stata caricata correttamente.");

        // §6.3: gate di qualità PRIMA della chiamata al modello — sotto soglia, blocco esplicito.
        var qualita = QualitaImmagine.Valuta(bytes, _qualitaImmagine);
        if (!qualita.Sufficiente)
        {
            throw new DocumentoIstruttoriaIlleggibileException(
                $"Foto del documento '{documentoId}' di qualità insufficiente, ricaricare una scansione/foto più nitida ({qualita.Motivo}).");
        }

        var opts = new AiRequestOptions
        {
            Model = modello,
            Instructions = Istruzioni,
            Temperature = 0f,
            Seed = seed,
            Messages = [AiMessage.UserWithBase64Image(CostruisciPrompt(campiSchema), Convert.ToBase64String(bytes), MediaTypeDa(nomeFile))],
            ResponseFormat = AiResponseFormat.JsonObject(),
        };

        var risposta = await aiClient.CreateResponseAsync(opts, ct);
        var parsed = JsonSerializer.Deserialize<EstrazioneCampiResponse>(risposta.Text ?? "{}", JsonInOpts);

        // Come nel percorso testo: un array di campi vuoto viola il contratto del prompt ed è un
        // segnale di estrazione fallita (immagine illeggibile), non "nessun dato".
        if (parsed?.Campi is null || parsed.Campi.Count == 0)
            throw new DocumentoIstruttoriaIlleggibileException($"Il modello non ha restituito alcun campo per lo schema di '{documentoId}': l'immagine potrebbe essere illeggibile.");

        return parsed.Campi.Select(c => MappaCampo(c, documentoId)).ToList();
    }

    private CampoEstrattoGenerico MappaCampo(CampoEstrattoLlm c, string documentoId)
    {
        var confidence = Math.Clamp(c.Confidence, 0d, 1d);
        var nota = c.Nota;
        var valore = c.Valore;
        var stato = valore is null ? StatoCampo.Assente : StatoCampo.Presente;
        string? gravitaValidatore = null;

        if (valore is not null)
        {
            var validatore = definizione.Validatori.FirstOrDefault(v => v.Campo == c.Nome);
            if (validatore is not null)
            {
                var esito = ValidatoriFormali.Valida(validatore.Tipo, valore);
                if (!esito.Valido)
                    (confidence, nota, stato, gravitaValidatore) = TrattamentoValidatoreFormale.PerFallimento(validatore.Gravita, confidence, ConfidenzaMassimaFormatoNonValido, esito.Motivo);
            }
        }

        // Blocco 3.5 (ordine di lavoro CQS, 1 settembre 2026): un revisore deve poter distinguere un
        // dato letto da un testo da uno letto da una foto — suffisso, mai prefisso: i prefissi
        // "BLOCCANTE"/"Da verificare:"/"Nota:" sono l'idioma che LiveTranslatorGenerico instrada
        // (TrattamentoValidatoreFormale), un suffisso non li tocca. Solo sui campi davvero letti
        // (valore non nullo) — un campo assente non ha bisogno di dire da dove non è stato letto.
        var notaConProvenienza = valore is null
            ? nota
            : nota is null ? "Lettura visiva (immagine)." : $"{nota} (lettura visiva)";

        return new CampoEstrattoGenerico(c.Nome, valore, confidence, new Provenienza(documentoId, null, valore), notaConProvenienza, stato, gravitaValidatore);
    }

    private static string MediaTypeDa(string? nomeFile) => Path.GetExtension(nomeFile ?? "").ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".webp" => "image/webp",
        _ => "image/jpeg",
    };

    private static string CostruisciPrompt(IReadOnlyList<CampoDefinito> campi) =>
        $"""
        Guarda l'immagine allegata (foto o scansione di un documento reale) ed estrai i campi
        elencati nello schema. Per ogni campo dello schema restituisci un oggetto con "nome" (uguale
        a quello nello schema), "valore" (stringa, null se non leggibile), "confidence" (0.0-1.0) e
        "nota" (opzionale, es. perché non leggibile). Restituisci un oggetto JSON con una singola
        proprietà "campi": array di questi oggetti.

        Schema campi attesi:
        {SerializzaSchema(campi)}
        """;

    private static string SerializzaSchema(IReadOnlyList<CampoDefinito> campi) => JsonSerializer.Serialize(
        campi.Select(c => new { nome = c.Nome, tipo = c.Tipo, obbligatorio = c.Obbligatorio, descrizione = c.Descrizione }),
        new JsonSerializerOptions { WriteIndented = false, DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull });
}
