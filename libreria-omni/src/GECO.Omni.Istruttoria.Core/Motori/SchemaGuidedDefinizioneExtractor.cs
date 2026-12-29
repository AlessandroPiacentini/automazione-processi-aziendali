using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using GECO.Omni.Abstractions;
using GECO.Omni.Memory;
using Microsoft.Extensions.Logging;

namespace GECO.Omni.Istruttoria.Core.Motori;

/// <summary>
/// Risposta strutturata attesa dall'LLM: un campo per ogni voce dello schema richiesto. F2.6:
/// <see cref="TestoOriginale"/>/<see cref="Pagina"/> — la sottostringa esatta letta e la pagina dichiarata
/// (04-architettura-prodotto.md §5) — sono opzionali (default <c>null</c>) così che una risposta senza
/// quei due campi (provider senza schema vincolato, <c>supportaOutputStrutturato: false</c>) resti valida.
/// </summary>
internal sealed record CampoEstrattoLlm(
    string Nome, string? Valore, double Confidence, string? Nota,
    [property: JsonPropertyName("testo_originale")] string? TestoOriginale = null,
    int? Pagina = null);

/// <summary>Involucro dell'array di campi nella risposta JSON dell'LLM.</summary>
internal sealed record EstrazioneCampiResponse(List<CampoEstrattoLlm>? Campi);

/// <summary>
/// Estrazione a campi schema-guided guidata dalla definizione attiva — equivalente generico di
/// <c>SchemaGuidedDocumentExtractor</c> (Cqs.Core): (a) parsing con <see cref="IDocumentParser"/>,
/// (b) chiamata LLM vincolata a <c>documenti[].campi</c>, (c) mappatura a
/// <see cref="CampoEstrattoGenerico"/> con provenienza sempre valorizzata — riquadro popolato da
/// <see cref="IRiquadroLocator"/> quando fornito e disponibile (Fase 5), altrimenti <c>null</c>.
///
/// <b>Confidence composita</b>: un campo il cui nome compare in <c>validatori[]</c> della definizione
/// (spec §3.2) viene passato a <see cref="ValidatoriFormali.Valida"/> — se il controllo fallisce, il
/// trattamento dipende da <c>validatori[].gravita</c> (Punto Policy Cliente, 31 agosto 2026, via
/// <see cref="TrattamentoValidatoreFormale.PerFallimento"/>): <c>bloccante</c> azzera la confidence e
/// ferma la pipeline, <c>attenzione</c> la forza a <see cref="ConfidenzaMassimaFormatoNonValido"/> (il
/// trattamento UNICO che esisteva prima di questo punto — invariato per i validatori già dichiarati
/// bloccanti in `cqs.yaml`, la cui traduzione reale era già "blocca" indipendentemente dal testo della
/// gravità), <c>informativa</c> non tocca la confidence. Stesso principio della confidence composita
/// cablata (<c>FieldFormatValidator</c>/<c>ConfidenzaComposita</c>, Cqs.Core), ora graduato per gravità
/// invece che uniforme. L'accordo cross-documento **non** è applicato qui (richiede la vista
/// sull'intera pratica): è compito di <c>ValutaConfrontiTool</c> (Istruttoria.Tools, Fase 4) —
/// separazione più netta della cablata, dove <c>EstraiDocumentoTool</c> faceva entrambe le cose.
///
/// <b>Fallimenti rumorosi</b>: testo vuoto dopo il parsing o un array di campi vuoto dal modello
/// lanciano <see cref="DocumentoIstruttoriaIlleggibileException"/>, mai un risultato silenzioso.
///
/// <b>Riquadro (Fase 5)</b>: <see cref="Provenienza.TestoSorgente"/> è il <em>valore estratto</em>
/// (non l'intero testo del documento) — è ciò che <paramref name="riquadroLocator"/> cerca sulla
/// pagina. Quando <paramref name="riquadroLocator"/> è <c>null</c>, o non trova un riquadro (D4: una
/// scansione, un valore riformattato dal modello rispetto al testo originale), <c>Riquadro</c> resta
/// <c>null</c> — mai un'eccezione, mai un riquadro inventato.
/// </summary>
public sealed class SchemaGuidedDefinizioneExtractor(
    DefinizioneFascicolo definizione,
    IDocumentParser documentParser,
    IAiResponsesClient aiClient,
    string? modello = null,
    IRiquadroLocator? riquadroLocator = null,
    ILogger<SchemaGuidedDefinizioneExtractor>? logger = null,
    bool supportaOutputStrutturato = true,
    PolicyClienteRisolta? policyCliente = null) : IDefinizioneDocumentExtractor
{
    /// <summary>Stesso valore di default di <c>ExtractionOptions.ConfidenzaMassimaFormatoNonValido</c> (Cqs.Core), per coerenza con la soglia HIL tipica.</summary>
    public const double ConfidenzaMassimaFormatoNonValido = 0.2;

    /// <summary>
    /// F2.7: <c>soglia_confidenza_minima</c> (`comune/documenti.yaml`, `policy_cliente_comune`) — un
    /// campo <see cref="StatoCampo.Presente"/> (nessun validatore fallito) con confidenza sotto questa
    /// soglia diventa <see cref="StatoCampo.DaVerificare"/>. Default <c>0</c> = disattivata (nessun
    /// esito cambia finché la misura del POC non indica un valore reale — stesso principio già usato
    /// per ogni altra manopola nuova di questo prodotto, "valori identici finché non decisi").
    /// </summary>
    private readonly decimal _sogliaConfidenzaMinima =
        policyCliente is not null && policyCliente.Valori.TryGetValue("soglia_confidenza_minima", out var s) ? s : 0m;

    /// <summary>Nome/descrizione dello schema JSON inviato quando <c>supportaOutputStrutturato</c> è vero.</summary>
    private const string NomeSchemaRisposta = "estrazione_campi";

    /// <summary>
    /// Tappa 2, Blocco A.1: causa isolata del difetto
    /// "01-pulito"/Mezzetta — <c>PdfDocumentParser</c> legge correttamente il testo del PDF (verificato
    /// leggendo il testo grezzo direttamente, bypassando l'LLM), ma il documento d'identità dichiara il
    /// codice fiscale con uno spazio fra ogni carattere ("CODICE FISCALE M Z Z D N L 4 4 S 2 8 D 6 1 2 O"
    /// — le caselle della CIE reale, non un difetto del generatore del corpus). Un LLM che legge
    /// caratteri isolati e spaziati perde occasionalmente il primo — non un bug deterministico, un
    /// limite noto di lettura di questo formato. Non correggibile lato prompt con certezza (il modello
    /// resta probabilistico); qui invece un controllo deterministico: se il valore restituito
    /// dall'LLM per un campo <c>codice-fiscale-it</c> non supera <see cref="ValidatoriFormali.Valida"/>,
    /// si cerca nel testo grezzo del documento una sequenza di 16 caratteri nella forma del CF con
    /// spaziatura tollerata fra un carattere e l'altro — usata **solo** se il candidato risultante
    /// supera per intero il checksum reale (mai un "quasi giusto" spacciato per corretto: la riparazione
    /// non può mai peggiorare le cose, solo confermare un valore verificabile che l'LLM ha letto male).
    /// </summary>
    private static readonly Regex CodiceFiscaleSpaziato = new(
        @"\b([A-Z])[ \t]?([A-Z])[ \t]?([A-Z])[ \t]?([A-Z])[ \t]?([A-Z])[ \t]?([A-Z])[ \t]?([0-9])[ \t]?([0-9])[ \t]?([A-EHLMPRST])[ \t]?([0-9])[ \t]?([0-9])[ \t]?([A-Z])[ \t]?([0-9])[ \t]?([0-9])[ \t]?([0-9])[ \t]?([A-Z])\b",
        RegexOptions.Compiled);

    /// <summary>
    /// F2.6: due campi in più per ogni voce (<c>testo_originale</c>, <c>pagina</c>) — la localizzazione
    /// ancorata (<see cref="IRiquadroLocator"/>) li usa per cercare prima nel punto giusto invece di
    /// scorrere l'intero documento. Dichiara anche il formato atteso per gli importi (il prompt non lo
    /// diceva prima di questo WP — la lettura robusta di "17.485,00"/"17485,00" esisteva già,
    /// <c>ComparatoreValori.ProvaAnalizzaDecimale</c>, D10, ma qui è il posto per chiederlo esplicitamente
    /// al modello, non per sostituire quella lettura).
    /// </summary>
    private const string Istruzioni =
        "Sei un motore di estrazione documentale per pratiche di istruttoria. Rispondi SOLO con un " +
        "oggetto JSON valido conforme al formato richiesto, senza markdown e senza commenti. Non " +
        "inventare mai un valore assente dal testo: se un campo non è presente, restituisci valore " +
        "null e confidence 0. Se la descrizione di un campo contiene un esempio fra virgolette, è " +
        "solo per spiegarti il formato atteso: non è mai un valore da restituire, nemmeno se il " +
        "testo non c'entra nulla con il documento atteso o non trovi nulla di meglio — in quel caso " +
        "il campo resta null. Il testo è diviso in pagine con separatori \"=== PAGINA n ===\": per ogni " +
        "campo trovato restituisci anche \"testo_originale\" (la sottostringa ESATTA che hai letto, " +
        "copiata carattere per carattere, senza riformattarla) e \"pagina\" (il numero della pagina dove " +
        "l'hai letta) — se il testo non porta separatori di pagina, lascia \"pagina\" null. Copia un " +
        "importo esattamente come è scritto nel documento (es. \"17.485,00\" o \"17485,00\"), non " +
        "riformattarlo tu: la lettura del formato è compito di chi riceve la risposta, non tuo.";

    private readonly DefinizioneSchemaProvider _schema = new(definizione);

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

        ParsedDocument parsed;
        try
        {
            parsed = await documentParser.ParseAsync(new MemoryStream(bytes), sourceUri: nomeFile, ct: ct);
        }
        catch (DocumentFormatNotSupportedException)
        {
            // Blocco 1 ("il pavimento", ordine di lavoro CQS, 1 settembre 2026): un'immagine (o
            // qualunque formato senza un parser testuale) non deve mai essere letta come testo — il
            // motore lo dichiara illeggibile qui, esplicitamente, invece di lasciare che
            // CompositeDocumentParser produca byte grezzi interpretati come testo e l'LLM inventi
            // valori plausibili da rumore.
            throw new DocumentoIstruttoriaIlleggibileException(
                $"Documento '{documentoId}' ({nomeFile}) illeggibile in questo formato — richiesta ricarica in PDF o testo.");
        }

        if (string.IsNullOrWhiteSpace(parsed.FullText))
            throw new DocumentoIstruttoriaIlleggibileException(
                $"Il testo estratto dal documento '{documentoId}' è vuoto (es. una scansione senza OCR): serve OCR o un nuovo caricamento del file.");

        // Blocco 1.2: un PDF con un livello testo PRESENTE ma irrisorio (poche decine di caratteri —
        // una pagina quasi certamente scansionata, dove il text layer è solo un artefatto residuo) è
        // altrettanto inaffidabile di uno vuoto. Soglia calibrata sul corpus reale: il documento più
        // corto che oggi funziona genuinamente (CodiceFiscale.pdf, prestito-personale) ha 76 caratteri
        // di testo — la soglia sta ben sotto, con margine, mai al limite di un caso reale.
        const int SogliaCaratteriMinimaAffidabile = 40;
        if (parsed.FullText.Trim().Length < SogliaCaratteriMinimaAffidabile)
            throw new DocumentoIstruttoriaIlleggibileException(
                $"Documento '{documentoId}' ({nomeFile}) illeggibile in questo formato — richiesta ricarica: il testo estratto è irrisorio ({parsed.FullText.Trim().Length} caratteri), probabile scansione senza livello testo utile.");

        var prompt = CostruisciPrompt(CostruisciTestoConPagine(parsed), campiSchema);
        EstrazioneCampiResponse risposta;
        try
        {
            risposta = supportaOutputStrutturato
                ? await EstraiConSchemaVincolatoAsync(prompt, ct)
                : await aiClient.OneShotAsync<EstrazioneCampiResponse>(prompt, model: modello, instructions: Istruzioni, temperature: 0f, ct: ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Diagnosi 288-cabrini — stessa classe di
            // difetto già chiusa più volte in questo progetto: un fallimento dello STRUMENTO (qui, la
            // chiamata al modello — OneShotAsync<T> non applica alcun ResponseFormat strict, un JSON
            // malformato o troncato fa fallire JsonSerializer.Deserialize) veniva propagato come
            // un'eccezione GENERICA, non come DocumentoIstruttoriaIlleggibileException — il suo
            // messaggio (es. un JsonException "'C' is an invalid start of a value...") non conteneva mai
            // "illeggibile"/"vuoto", la sottostringa che SuEstraiDocumentoCompletato (LiveTranslatorGenerico)
            // usa per riconoscere un documento illeggibile: un fallimento reale veniva scartato in
            // silenzio invece di produrre il rifiuto esplicito già esistente per ogni altro caso di
            // lettura fallita. Ricondotto qui allo stesso canale, con la causa originale come InnerException
            // per non perdere la diagnosi.
            logger?.LogWarning(ex, "estrazione fallita per '{DocumentoId}' — la chiamata al modello non ha prodotto un JSON valido/completo.", documentoId);
            throw new DocumentoIstruttoriaIlleggibileException(
                $"Documento '{documentoId}' illeggibile: l'estrazione non è riuscita — richiesta ricarica o nuovo tentativo.", ex);
        }

        if (risposta.Campi is null || risposta.Campi.Count == 0)
            throw new DocumentoIstruttoriaIlleggibileException($"Il modello non ha restituito alcun campo per lo schema di '{documentoId}'.");

        // Diagnosi 288-cabrini, secondo meccanismo (riprodotto dal vivo: nessuna eccezione .NET nei log
        // esistenti di EstraiDocumentoTool durante il fallimento osservato, quindi non il ramo sopra) —
        // il modello ha risposto con un JSON tecnicamente valido ma di contenuto vuoto: OGNI campo dello
        // schema del documento marcato assente. Per un documento realmente presente e classificato
        // correttamente (schema costruito apposta per quel tipo di documento) questo non è mai un esito
        // legittimo — è indistinguibile da un'estrazione fallita silenziosamente, e finiva a valle come
        // "campo obbligatorio mancante" (fuorviante: sembra un dato assente dallo schema del prodotto,
        // non un'estrazione che non ha funzionato). Stesso trattamento del ramo sopra: mai un documento
        // che prosegue come se fosse vuoto, sempre un rifiuto esplicito che nomina la causa.
        if (risposta.Campi.All(c => c.Valore is null))
        {
            logger?.LogWarning(
                "estrazione di '{DocumentoId}': TUTTI i {N} campi dello schema sono tornati null — trattato come estrazione fallita, non come documento vuoto.",
                documentoId, risposta.Campi.Count);
            throw new DocumentoIstruttoriaIlleggibileException(
                $"Documento '{documentoId}' illeggibile: il modello non ha trovato nessuno dei {risposta.Campi.Count} campi previsti — probabile estrazione fallita, non un documento genuinamente vuoto. Richiesta ricarica o nuovo tentativo.");
        }

        // F2.7: ogni campo dello SCHEMA (non solo quelli che il modello ha scelto di restituire) deve
        // comparire nel risultato — un campo che il modello omette del tutto dalla risposta (a
        // differenza di un campo restituito con valore null, già gestito) prima di questo WP spariva
        // silenziosamente dall'elenco invece di comparire come Assente: indistinguibile, per chi legge
        // il risultato, da "questo campo non fa parte dello schema del documento".
        var nomiRestituiti = risposta.Campi.Select(c => c.Nome).ToHashSet();
        var campiMancantiDalloSchema = campiSchema.Where(c => !nomiRestituiti.Contains(c.Nome))
            .Select(c => new CampoEstrattoLlm(c.Nome, null, 0d, "Campo atteso dallo schema, non restituito dal modello."));

        return risposta.Campi.Concat(campiMancantiDalloSchema)
            .Select(c => MappaCampo(c, documentoId, bytes, parsed.FullText)).ToList();
    }

    private CampoEstrattoGenerico MappaCampo(CampoEstrattoLlm c, string documentoId, byte[] contenutoDocumento, string testoDocumento)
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
                if (!esito.Valido && validatore.Tipo == TipoValidatoreValori.CodiceFiscaleIt &&
                    TentaRiparazioneCodiceFiscale(testoDocumento) is { } riparato)
                {
                    valore = riparato;
                    nota = "Codice fiscale corretto automaticamente: il documento lo riporta con uno spazio fra ogni carattere (es. le caselle di una CIE), l'estrazione LLM ne aveva perso uno; il valore usato qui supera per intero il checksum.";
                    // Stato resta Presente/GravitaValidatore null: riparato e verificato, non "corretto
                    // ma ancora in dubbio" — il checksum è passato per intero sul valore riparato.
                }
                else if (!esito.Valido)
                    (confidence, nota, stato, gravitaValidatore) = TrattamentoValidatoreFormale.PerFallimento(validatore.Gravita, confidence, ConfidenzaMassimaFormatoNonValido, esito.Motivo);
            }

            // F2.7: la soglia di confidenza si applica SOLO quando nessun validatore ha già deciso lo
            // stato (un validatore bloccante/attenzione ha già la sua propria degradazione, più
            // specifica di una soglia generica — non si sommano i due meccanismi sullo stesso campo).
            if (stato == StatoCampo.Presente && _sogliaConfidenzaMinima > 0m && (decimal)confidence < _sogliaConfidenzaMinima)
            {
                stato = StatoCampo.DaVerificare;
                nota = $"Da verificare: confidenza {confidence:0.00} sotto la soglia di policy {_sogliaConfidenzaMinima:0.00}.";
            }
        }

        // F2.6: localizzazione ancorata — cerca prima testo_originale (la sottostringa esatta dichiarata
        // dal modello) sulla pagina dichiarata, poi il valore normalizzato sulla stessa pagina, poi in
        // tutto il documento (IRiquadroLocator.Localizza, ordine di priorità nel suo stesso commento).
        // Nessuna ricerca se non c'è un valore da cercare o nessun locator è stato fornito — comportamento
        // di prima in entrambi i casi (Riquadro/MetodoLocalizzazione restano null, non "non-trovato": non è
        // stato nemmeno tentato).
        var esitoLocalizzazione = valore is null || riquadroLocator is null
            ? null
            : riquadroLocator.Localizza(contenutoDocumento, c.TestoOriginale, c.Pagina, valore);

        // Provenienza.TestoSorgente: F2.6 corregge il difetto dichiarato nel commento del record (prima
        // conteneva il VALORE normalizzato, non il testo originale) — ora è davvero testo_originale
        // quando il modello lo dichiara; ricade sul valore quando non lo dichiara (provider senza schema
        // vincolato, supportaOutputStrutturato: false) — stesso comportamento di prima in quel caso.
        var testoSorgente = c.TestoOriginale ?? valore;
        return new CampoEstrattoGenerico(c.Nome, valore, confidence,
            new Provenienza(documentoId, esitoLocalizzazione?.Riquadro, testoSorgente, esitoLocalizzazione?.Metodo), nota, stato, gravitaValidatore);
    }

    /// <summary>
    /// F2.6: divide <see cref="ParsedDocument.FullText"/> in pagine usando le <see cref="ParsedDocument.Sections"/>
    /// del parser (04-architettura-prodotto.md §5) — <c>"=== PAGINA n ==="</c> prima del testo di ogni
    /// sezione con un <see cref="DocumentSection.PageNumber"/> noto. Se nessuna sezione porta un numero di
    /// pagina (formati senza impaginazione — DOCX, TXT, MD, HTML), ricade su <see cref="ParsedDocument.FullText"/>
    /// senza separatori: il modello non può dichiarare una pagina che non esiste, e il locatore userà solo
    /// la ricerca sull'intero documento (comportamento di prima).
    /// </summary>
    private static string CostruisciTestoConPagine(ParsedDocument parsed)
    {
        if (parsed.Sections.Count == 0 || parsed.Sections.All(s => s.PageNumber is null))
            return parsed.FullText;

        var sb = new StringBuilder();
        foreach (var sezione in parsed.Sections)
        {
            if (sezione.PageNumber is { } pagina)
                sb.Append("=== PAGINA ").Append(pagina).Append(" ===\n");
            sb.Append(sezione.Text).Append('\n');
        }
        return sb.ToString();
    }

    /// <summary>
    /// F2.6: schema JSON strict per <see cref="EstrazioneCampiResponse"/> — chiavi allineate a
    /// <see cref="CampoEstrattoLlm"/> (snake_case dove dichiarato con <see cref="JsonPropertyNameAttribute"/>).
    /// Tipi unione (<c>["string","null"]</c>) ammessi: il provider pinnato oggi (OpenAI via Chat
    /// Completions/Responses) li accetta; un provider che non li accetta (es. Anthropic diretto — vedi
    /// <c>Ordini.Core/CLAUDE.md</c>, "Schema senza tipi unione") deve passare
    /// <c>supportaOutputStrutturato: false</c>, non usare questo schema.
    /// </summary>
    private const string SchemaRisposta =
        """
        {
          "type": "object",
          "properties": {
            "campi": {
              "type": "array",
              "items": {
                "type": "object",
                "properties": {
                  "nome": { "type": "string" },
                  "valore": { "type": ["string", "null"] },
                  "testo_originale": { "type": ["string", "null"] },
                  "pagina": { "type": ["integer", "null"] },
                  "confidence": { "type": "number" },
                  "nota": { "type": ["string", "null"] }
                },
                "required": ["nome", "valore", "testo_originale", "pagina", "confidence", "nota"],
                "additionalProperties": false
              }
            }
          },
          "required": ["campi"],
          "additionalProperties": false
        }
        """;

    private async Task<EstrazioneCampiResponse> EstraiConSchemaVincolatoAsync(string prompt, CancellationToken ct)
    {
        var opzioni = new AiRequestOptions
        {
            Model = modello,
            Instructions = Istruzioni,
            Temperature = 0f,
            Messages = [AiMessage.User(prompt)],
            ResponseFormat = AiResponseFormat.JsonSchema(NomeSchemaRisposta, SchemaRisposta, "Campi estratti da un documento di istruttoria", strict: true),
        };
        var risposta = await aiClient.CreateResponseAsync(opzioni, ct);
        return JsonSerializer.Deserialize<EstrazioneCampiResponse>(risposta.Text ?? "{}", new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new JsonException("Deserializzazione della risposta strutturata ha restituito null.");
    }

    /// <summary>
    /// Cerca nel testo grezzo del documento un codice fiscale scritto con spaziatura fra i caratteri
    /// (tollerante anche a zero spazi, quindi copre pure un CF già contiguo altrove nel testo) e
    /// restituisce il **primo** candidato che supera per intero <see cref="ValidatoriFormali.ValidaCodiceFiscale"/>
    /// — mai un candidato che fallisce il checksum, per quanto somigliante. <c>null</c> se nessun
    /// candidato nel testo è verificabile.
    /// </summary>
    private static string? TentaRiparazioneCodiceFiscale(string testoDocumento)
    {
        foreach (Match m in CodiceFiscaleSpaziato.Matches(testoDocumento))
        {
            var sb = new StringBuilder(16);
            for (var i = 1; i <= 16; i++)
                sb.Append(m.Groups[i].Value);
            var candidato = sb.ToString();
            if (ValidatoriFormali.ValidaCodiceFiscale(candidato).Valido)
                return candidato;
        }
        return null;
    }

    private static string CostruisciPrompt(string testoDocumento, IReadOnlyList<CampoDefinito> campi) =>
        $"""
        Estrai dal testo del documento seguente i campi elencati nello schema. Per ogni campo dello
        schema restituisci un oggetto con "nome" (uguale a quello nello schema), "valore" (stringa,
        null se non trovato), "testo_originale" (la sottostringa esatta che hai letto per questo
        valore, copiata carattere per carattere — null se il campo è assente), "pagina" (il numero di
        pagina dove hai letto "testo_originale", dai separatori "=== PAGINA n ===" — null se il testo
        non ha separatori di pagina o il campo è assente), "confidence" (0.0-1.0) e "nota" (opzionale).
        Restituisci un oggetto JSON con una singola proprietà "campi": array di questi oggetti.

        Schema campi attesi:
        {SerializzaSchema(campi)}

        Testo del documento:
        {testoDocumento}
        """;

    private static string SerializzaSchema(IReadOnlyList<CampoDefinito> campi) => JsonSerializer.Serialize(
        campi.Select(c => new { nome = c.Nome, tipo = c.Tipo, obbligatorio = c.Obbligatorio, descrizione = c.Descrizione }),
        new JsonSerializerOptions { WriteIndented = false, DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull });
}
