using System.Text.RegularExpressions;
using GECO.Omni.Abstractions;
using GECO.Omni.Memory;

namespace GECO.Omni.Istruttoria.Core.Motori;

/// <summary>Risposta strutturata attesa dal classificatore LLM (fallback su contenuto).</summary>
internal sealed record ClassificazioneLlmResponse(string? Tipo, double Confidence, string? Motivo);

/// <summary>Esito della classificazione: <see cref="TipoDocumentoId"/> è l'id del documento nella definizione attiva, <c>null</c> se non riconosciuto.</summary>
public sealed record ClassificazioneDocumentoGenerica(string? TipoDocumentoId, double Confidence, string Metodo);

/// <summary>Riconosce il tipo di documento di una definizione attiva.</summary>
public interface IDefinizioneDocumentTypeClassifier
{
    /// <summary>Classifica il documento dal nome file (costo zero) o, in fallback, dal contenuto (una chiamata LLM economica).</summary>
    Task<ClassificazioneDocumentoGenerica> ClassificaAsync(Stream contenuto, string nomeFile, CancellationToken ct = default);
}

/// <summary>
/// Riconosce autonomamente il tipo di documento definito in <c>documenti[]</c> — equivalente generico
/// di <c>DocumentTypeClassifier</c> (Cqs.Core), guidato dalla <see cref="DefinizioneFascicolo"/> attiva
/// invece che dall'enum <c>TipoDocumento</c> cablato. Stessi due passi, dal più economico al più
/// costoso:
/// <list type="number">
/// <item><b>Euristica dal nome file</b> (gratuita): confronta lo stem normalizzato del file (tolti i
/// suffissi di variante <c>.foto</c>/<c>.scan</c> del corpus e i separatori) con l'id del documento e
/// con ogni <c>riconoscimento.alias_nome_file</c> dichiarato, normalizzati allo stesso modo.</item>
/// <item><b>Fallback sul contenuto</b> (una chiamata LLM economica) contro il catalogo dei documenti
/// definiti, con <c>riconoscimento.indizi_contenuto</c> per la disambiguazione fra documenti che
/// condividono uno schema campi simile.</item>
/// </list>
/// Deliberatamente permissivo sui fallimenti (gira in anteprima, prima della conferma dell'utente):
/// un file ambiguo o un errore di rete degradano a <c>TipoDocumentoId: null</c>, mai un'eccezione.
/// </summary>
public sealed partial class DefinizioneDocumentTypeClassifier(
    DefinizioneFascicolo definizione,
    IDocumentParser documentParser,
    IAiResponsesClient aiClient,
    string? modello = null) : IDefinizioneDocumentTypeClassifier
{
    private const string Istruzioni =
        "Sei un classificatore di documenti per pratiche di istruttoria. Ti viene mostrato il testo o " +
        "l'immagine di un documento reale e un elenco chiuso di tipi possibili, ciascuno con una breve " +
        "descrizione. Rispondi SOLO con un oggetto JSON valido conforme al formato richiesto, senza " +
        "markdown e senza commenti. Se il documento non corrisponde a nessuno dei tipi elencati, o non " +
        "sei ragionevolmente sicuro, restituisci tipo null e confidence 0 — non indovinare.";

    private static readonly HashSet<string> EstensioniImmagine =
        new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".webp" };

    private static readonly string[] SuffissiVarianteDaRimuovere = [".foto", ".scan"];

    private static readonly Regex CaratteriNonAlfanumerici = CaratteriNonAlfanumericiRegex();

    [GeneratedRegex("[^a-z0-9]")]
    private static partial Regex CaratteriNonAlfanumericiRegex();

    /// <inheritdoc />
    public async Task<ClassificazioneDocumentoGenerica> ClassificaAsync(Stream contenuto, string nomeFile, CancellationToken ct = default)
    {
        var daNome = ClassificaDaNomeFile(nomeFile);
        if (daNome is not null)
            return new ClassificazioneDocumentoGenerica(daNome, Confidence: 1.0, Metodo: "nome file");

        try
        {
            return await ClassificaDaContenutoAsync(contenuto, nomeFile, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new ClassificazioneDocumentoGenerica(TipoDocumentoId: null, Confidence: 0, Metodo: "contenuto");
        }
    }

    private string? ClassificaDaNomeFile(string nomeFile)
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

        foreach (var documento in definizione.Documenti)
        {
            if (Normalizza(documento.Id) == normalizzato)
                return documento.Id;
            if (documento.Riconoscimento.AliasNomeFile.Any(alias => Normalizza(alias) == normalizzato))
                return documento.Id;
        }

        return null;
    }

    private static string Normalizza(string s) => CaratteriNonAlfanumerici.Replace(s.ToLowerInvariant(), "");

    private async Task<ClassificazioneDocumentoGenerica> ClassificaDaContenutoAsync(Stream contenuto, string nomeFile, CancellationToken ct)
    {
        var estensione = Path.GetExtension(nomeFile);
        var risposta = EstensioniImmagine.Contains(estensione)
            ? await ClassificaImmagineAsync(contenuto, nomeFile, ct)
            : await ClassificaTestoAsync(contenuto, nomeFile, ct);

        var documento = risposta?.Tipo is { Length: > 0 } tipo
            ? definizione.Documenti.FirstOrDefault(d => string.Equals(d.Id, tipo, StringComparison.OrdinalIgnoreCase))
            : null;

        return documento is null
            ? new ClassificazioneDocumentoGenerica(TipoDocumentoId: null, Confidence: 0, Metodo: "contenuto")
            : new ClassificazioneDocumentoGenerica(documento.Id, Confidence: Math.Clamp(risposta!.Confidence, 0d, 1d), Metodo: "contenuto");
    }

    private async Task<ClassificazioneLlmResponse?> ClassificaTestoAsync(Stream contenuto, string nomeFile, CancellationToken ct)
    {
        var parsed = await documentParser.ParseAsync(contenuto, sourceUri: nomeFile, ct: ct);
        if (string.IsNullOrWhiteSpace(parsed.FullText))
            return null;

        var estratto = parsed.FullText.Length > 2000 ? parsed.FullText[..2000] : parsed.FullText;

        return await aiClient.OneShotAsync<ClassificazioneLlmResponse>(
            CostruisciPrompt(nomeFile, testoDocumento: estratto),
            model: modello,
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
            Model = modello,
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

    private string CostruisciPrompt(string nomeFile, string? testoDocumento) =>
        $"""
        Nome del file: "{nomeFile}".
        {(testoDocumento is null ? "Guarda l'immagine allegata (foto o scansione del documento)." : $"Testo estratto dal documento:\n{testoDocumento}")}

        Elenco chiuso dei tipi possibili (usa esattamente uno di questi id in "tipo", oppure null se
        nessuno corrisponde):
        {CatalogoDescrizioni()}

        Restituisci un oggetto JSON con "tipo" (uno degli id sopra, o null), "confidence" (0.0-1.0) e
        "motivo" (breve, opzionale).
        """;

    private string CatalogoDescrizioni() => string.Join("\n", definizione.Documenti
        .Select(d => $"- {d.Id}: {d.Nome}. {d.Riconoscimento.IndiziContenuto}".TrimEnd('.', ' ') + "."));
}
