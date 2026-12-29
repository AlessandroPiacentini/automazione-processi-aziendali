using System.Text.RegularExpressions;
using GECO.Omni.Abstractions;
using GECO.Omni.Memory;

namespace GECO.Omni.Cqs.Core;

/// <summary>Risposta strutturata attesa dal classificatore LLM (fallback su contenuto).</summary>
internal sealed record ClassificazioneLlmResponse(string? Tipo, double Confidence, string? Motivo);

/// <summary>
/// Riconosce autonomamente il <see cref="TipoDocumento"/> di un documento, per il percorso di
/// caricamento libero del portale demo (task: "il sistema deve capire in autonomia... dal contenuto
/// dal titolo"). Due passi, dal più economico al più costoso:
/// <list type="number">
/// <item>
/// <b>Euristica dal nome file</b> (gratuita, nessuna chiamata AI): se lo stem del file coincide con
/// un valore di <see cref="TipoDocumento"/> (ignorando maiuscole/minuscole, separatori e i suffissi
/// <c>.foto</c>/<c>.scan</c> usati dal corpus per le varianti degradate), quel tipo è la risposta.
/// Copre a costo zero qualunque cartella i cui file si chiamano già come lo schema (es.
/// <c>data/demo_per_caso</c>: <c>ObisM.pdf</c>, <c>CertificazioneUnica.pdf</c>...).
/// </item>
/// <item>
/// <b>Fallback sul contenuto</b> (una chiamata LLM economica, solo se il nome non ha dato esito):
/// testo (pdf/docx/txt/md/html, via <see cref="IDocumentParser"/>) o immagine (jpg/png/webp, stesso
/// canale di <see cref="VisionDocumentExtractor"/>) contro un catalogo dei 16 tipi con una riga di
/// descrizione ciascuno — necessario perché tre gruppi condividono lo schema campi
/// (<see cref="DocumentExtractionSchemas"/>: OBIS/M-Cedolino pensione-Comunicazione cedibilità,
/// SECCI-Contratto, Visura-Conteggio estintivo) e non sono distinguibili dai soli campi.
/// </item>
/// </list>
/// <b>Deliberatamente permissivo sui fallimenti</b> (a differenza degli estrattori, che sono
/// rumorosi di proposito — <see cref="DocumentoIlleggibileException"/>): questo componente gira in
/// fase di anteprima, prima che l'utente abbia confermato di voler procedere. Un file ambiguo o un
/// errore di rete durante la classificazione producono <c>Tipo: null</c> (mostrato come "da
/// classificare a mano" in anteprima), mai un'eccezione che farebbe fallire l'intero caricamento per
/// colpa di un solo file.
/// </summary>
public sealed class DocumentTypeClassifier(
    IDocumentParser documentParser,
    IAiResponsesClient aiClient,
    ExtractionOptions? options = null) : IDocumentTypeClassifier
{
    private const string Istruzioni =
        "Sei un classificatore di documenti per pratiche di Cessione del Quinto (CQS). Ti viene " +
        "mostrato il testo o l'immagine di un documento reale e un elenco chiuso di tipi possibili, " +
        "ciascuno con una breve descrizione. Rispondi SOLO con un oggetto JSON valido conforme al " +
        "formato richiesto, senza markdown e senza commenti. Se il documento non corrisponde a " +
        "nessuno dei tipi elencati, o non sei ragionevolmente sicuro, restituisci tipo null e " +
        "confidence 0 — non indovinare.";

    private static readonly HashSet<string> EstensioniImmagine =
        new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".webp" };

    private static readonly string[] SuffissiVarianteDaRimuovere = [".foto", ".scan"];

    private static readonly Regex CaratteriNonAlfanumerici = new("[^a-z0-9]", RegexOptions.Compiled);

    private readonly ExtractionOptions _options = options ?? new ExtractionOptions();

    /// <inheritdoc/>
    public async Task<ClassificazioneDocumento> ClassificaAsync(Stream contenuto, string nomeFile, CancellationToken ct = default)
    {
        var daNome = ClassificaDaNomeFile(nomeFile);
        if (daNome is not null)
            return new ClassificazioneDocumento(daNome, Confidence: 1.0, Metodo: "nome file");

        try
        {
            return await ClassificaDaContenutoAsync(contenuto, nomeFile, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Best-effort per progettazione (vedi doc della classe): un file illeggibile o un
            // problema di rete in questa fase non deve far fallire l'intero caricamento, solo
            // lasciare questo file "da classificare a mano" in anteprima.
            return new ClassificazioneDocumento(Tipo: null, Confidence: 0, Metodo: "contenuto");
        }
    }

    /// <summary>
    /// Confronta lo stem del nome file (tolti i suffissi di variante e l'estensione, normalizzato
    /// rimuovendo separatori) con ciascun valore di <see cref="TipoDocumento"/>. Nessuna chiamata AI.
    /// </summary>
    private static TipoDocumento? ClassificaDaNomeFile(string nomeFile)
    {
        var stem = Path.GetFileNameWithoutExtension(nomeFile);
        foreach (var suffisso in SuffissiVarianteDaRimuovere)
        {
            if (stem.EndsWith(suffisso, StringComparison.OrdinalIgnoreCase))
                stem = stem[..^suffisso.Length];
        }

        var normalizzato = Normalizza(stem);
        if (normalizzato.Length == 0)
            return null;

        foreach (var tipo in Enum.GetValues<TipoDocumento>())
        {
            if (Normalizza(tipo.ToString()) == normalizzato)
                return tipo;
        }

        return null;
    }

    private static string Normalizza(string s) => CaratteriNonAlfanumerici.Replace(s.ToLowerInvariant(), "");

    private async Task<ClassificazioneDocumento> ClassificaDaContenutoAsync(Stream contenuto, string nomeFile, CancellationToken ct)
    {
        var estensione = Path.GetExtension(nomeFile);
        var risposta = EstensioniImmagine.Contains(estensione)
            ? await ClassificaImmagineAsync(contenuto, nomeFile, ct)
            : await ClassificaTestoAsync(contenuto, nomeFile, ct);

        if (risposta?.Tipo is null || !Enum.TryParse<TipoDocumento>(risposta.Tipo, ignoreCase: true, out var tipo))
            return new ClassificazioneDocumento(Tipo: null, Confidence: 0, Metodo: "contenuto");

        return new ClassificazioneDocumento(tipo, Confidence: Math.Clamp(risposta.Confidence, 0d, 1d), Metodo: "contenuto");
    }

    private async Task<ClassificazioneLlmResponse?> ClassificaTestoAsync(Stream contenuto, string nomeFile, CancellationToken ct)
    {
        var parsed = await documentParser.ParseAsync(contenuto, sourceUri: nomeFile, ct: ct);
        if (string.IsNullOrWhiteSpace(parsed.FullText))
            return null;

        // Solo un estratto: la classificazione non ha bisogno del documento intero, e tenerlo corto
        // mantiene questa chiamata economica anche su documenti lunghi.
        var estratto = parsed.FullText.Length > 2000 ? parsed.FullText[..2000] : parsed.FullText;

        return await aiClient.OneShotAsync<ClassificazioneLlmResponse>(
            CostruisciPrompt(nomeFile, testoDocumento: estratto),
            model: _options.Model,
            instructions: Istruzioni,
            temperature: 0f,
            ct: ct);
    }

    private async Task<ClassificazioneLlmResponse?> ClassificaImmagineAsync(Stream contenuto, string nomeFile, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        await contenuto.CopyToAsync(buffer, ct);
        var bytes = buffer.ToArray();
        if (bytes.Length == 0)
            return null;

        var opts = new AiRequestOptions
        {
            Model = _options.Model,
            Instructions = Istruzioni,
            Temperature = 0f,
            Messages = [AiMessage.UserWithBase64Image(CostruisciPrompt(nomeFile, testoDocumento: null), Convert.ToBase64String(bytes), MediaTypeDa(nomeFile))],
            ResponseFormat = AiResponseFormat.JsonObject(),
        };

        var risposta = await aiClient.CreateResponseAsync(opts, ct);
        return System.Text.Json.JsonSerializer.Deserialize<ClassificazioneLlmResponse>(
            risposta.Text ?? "{}", new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
    }

    private static string MediaTypeDa(string nomeFile) => Path.GetExtension(nomeFile).ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".webp" => "image/webp",
        _ => "image/jpeg",
    };

    private static string CostruisciPrompt(string nomeFile, string? testoDocumento) =>
        $"""
        Nome del file: "{nomeFile}".
        {(testoDocumento is null ? "Guarda l'immagine allegata (foto o scansione del documento)." : $"Testo estratto dal documento:\n{testoDocumento}")}

        Elenco chiuso dei tipi possibili (usa esattamente uno di questi nomi in "tipo", oppure null
        se nessuno corrisponde):
        {CatalogoDescrizioni}

        Restituisci un oggetto JSON con "tipo" (uno dei nomi sopra, o null), "confidence" (0.0-1.0) e
        "motivo" (breve, opzionale).
        """;

    private static readonly string CatalogoDescrizioni = string.Join("\n", Enum.GetValues<TipoDocumento>()
        .Select(t => $"- {t}: {DescrizioneClassificazione(t)}"));

    /// <summary>
    /// Descrizione per la disambiguazione — più dettagliata di <c>TipoDocumentoDisplayNames</c> sui
    /// tre gruppi che condividono lo schema campi in <see cref="DocumentExtractionSchemas"/>, dove
    /// il nome soltanto non basta a distinguerli.
    /// </summary>
    private static string DescrizioneClassificazione(TipoDocumento tipo) => tipo switch
    {
        TipoDocumento.DocumentoIdentita => "documento d'identità (carta d'identità o equivalente): foto, dati anagrafici, numero e date di rilascio/scadenza.",
        TipoDocumento.CodiceFiscale => "tessera sanitaria / codice fiscale: mostra soprattutto il codice fiscale della persona, pochi altri dati.",
        TipoDocumento.BustaPaga => "busta paga / cedolino stipendio di un dipendente PRIVATO: intestata al datore di lavoro, con retribuzione lorda, netto mensile, trattenute, periodo di competenza.",
        TipoDocumento.CertificatoStipendioQuotaCedibile => "certificato di stipendio e quota cedibile emesso dal datore di lavoro PRIVATO ai fini della cessione del quinto: riporta esplicitamente quota cedibile disponibile e già impegnata.",
        TipoDocumento.CertificazioneUnica => "Certificazione Unica (CU), modello fiscale annuale dell'Agenzia delle Entrate: riepiloga i redditi dell'intero anno e le ritenute IRPEF — non è un cedolino mensile.",
        TipoDocumento.ObisM => "modello OBIS/M INPS: il cedolino pensione mensile standard INPS, intestato esplicitamente \"OBIS/M\" o \"OBIS M\", con importo lordo/netto mensile e quota cedibile.",
        TipoDocumento.CedolinoPensione => "cedolino pensione INPS che NON è intestato \"OBIS/M\" (altro formato/ente pensionistico): stessa funzione dell'OBIS/M ma senza quell'intestazione specifica.",
        TipoDocumento.ComunicazioneCedibilitaInps => "comunicazione di cedibilità INPS (modulo AP107): un modulo/lettera ufficiale che attesta la quota cedibile calcolata da INPS — non è il cedolino pensione stesso.",
        TipoDocumento.AllegatoB1Noipa => "Allegato B1 RGS/NoiPA: attestazione telematica della quota cedibile per i dipendenti PUBBLICI via NoiPA, validità 60 giorni.",
        TipoDocumento.AttoCessioneBenestare => "atto di cessione del quinto con notifica e benestare del terzo ceduto (ATC): documento contrattuale che formalizza la cessione, spesso con firme e riferimento alle rate.",
        TipoDocumento.PolizzaVitaImpiego => "polizza assicurativa obbligatoria vita (e impiego): copertura assicurativa legata alla cessione, con compagnia, assicurato, capitale assicurato.",
        TipoDocumento.EstrattoConto => "estratto conto bancario: intestatario, IBAN, saldo/movimenti — usato per verificare l'accredito di stipendio/pensione.",
        TipoDocumento.Secci => "SECCI, modello europeo di informativa PRECONTRATTUALE standardizzata sul credito ai consumatori: intestato esplicitamente \"SECCI\" o \"Informazioni europee di base sul credito ai consumatori\", mostra TAN/TAEG prima della firma.",
        TipoDocumento.ContrattoPianoAmmortamento => "contratto di finanziamento GIÀ FIRMATO con piano di ammortamento (tabella delle rate): il contratto vero e proprio, non l'informativa precontrattuale SECCI.",
        TipoDocumento.VisuraSicCrif => "visura presso i Sistemi di Informazioni Creditizie (SIC/CRIF): un report sui rapporti di credito esistenti della persona, tipicamente intestato \"CRIF\" o \"Centrale Rischi\".",
        TipoDocumento.ConteggioEstintivo => "conteggio estintivo: quantifica il debito residuo di un finanziamento precedente da estinguere per un rinnovo/consolidamento — un conteggio con un importo di estinzione, non una visura.",
        _ => tipo.ToString(),
    };
}
